using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Windows.AI.MachineLearning;
using Windows.Foundation;

namespace Kadraj.Speech
{
    /// <summary>A word that was heard, in seconds from the beginning of the sound.</summary>
    struct EarWord
    {
        public string Text;
        public double Start, End;
    }

    /// <summary>
    /// Writes down what is said, on this computer: a small transducer (FastConformer, TDT) that Windows itself runs. Only the
    /// model has to be fetched for it, see SpeechModel. MTA threads.
    /// </summary>
    sealed class Ear : IDisposable
    {
        public const int Rate = 16000;
        /// <summary>Seconds for one step of the encoder</summary>
        const double Step = 0.08;
        /// <summary>More tokens than that in one step are an echo of the model.</summary>
        const int MostPerStep = 5;

        [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMemoryBufferByteAccess
        {
            void GetBuffer(out IntPtr buffer, out uint capacity);
        }

        readonly LearningModelSession encoder, decoder, joiner;
        /// <summary>What a model calls its inputs and outputs differs, but not their order.</summary>
        readonly string[] sound, before, after, both;
        readonly string[] tokens;
        readonly int state;
        readonly Mel mel = new Mel();

        public Ear(string folder)
        {
            string[] lines = File.ReadAllLines(Path.Combine(folder, "tokens.txt"), Encoding.UTF8);
            tokens = new string[lines.Length];
            foreach (string l in lines)
            {
                int at = l.LastIndexOf(' ');
                tokens[int.Parse(l.Substring(at + 1))] = l.Substring(0, at);
            }
            encoder = Open(Path.Combine(folder, "encoder.onnx"));
            decoder = Open(Path.Combine(folder, "decoder.onnx"));
            joiner = Open(Path.Combine(folder, "joiner.onnx"));
            sound = Names(encoder.Model.InputFeatures);
            before = Names(decoder.Model.InputFeatures);
            after = Names(decoder.Model.OutputFeatures);
            both = Names(joiner.Model.InputFeatures);
            IReadOnlyList<long> shape = ((TensorFeatureDescriptor)decoder.Model.InputFeatures[2]).Shape;
            state = (int)shape[shape.Count - 1];
        }

        static string[] Names(IReadOnlyList<ILearningModelFeatureDescriptor> features)
        {
            string[] names = new string[features.Count];
            for (int i = 0; i < names.Length; i++) names[i] = features[i].Name;
            return names;
        }

        static LearningModelSession Open(string file)
        {
            return new LearningModelSession(LearningModel.LoadFromFilePath(file), new LearningModelDevice(LearningModelDeviceKind.Cpu));
        }

        public void Dispose()
        {
            encoder.Dispose();
            decoder.Dispose();
            joiner.Dispose();
        }

        /// <param name="samples">16 000 a second, up to about half a minute</param>
        public List<EarWord> Listen(float[] samples)
        {
            List<EarWord> words = new List<EarWord>();
            int frames;
            float[] picture = mel.Of(samples, out frames);
            float[] heard;
            int width, steps;
            LearningModelBinding b = new LearningModelBinding(encoder);
            b.Bind(sound[0], TensorFloat.CreateFromArray(new long[] { 1, Mel.Bands, frames }, picture));
            b.Bind(sound[1], TensorInt64Bit.CreateFromArray(new long[] { 1 }, new long[] { frames }));
            using (Outputs o = new Outputs(encoder.Evaluate(b, "")))
            {
                TensorFloat t = (TensorFloat)o[encoder.Model.OutputFeatures[0].Name];
                width = (int)t.Shape[1];
                steps = (int)t.Shape[2];
                heard = Read(t);
            }

            float[] h = new float[state], c = new float[state], said = null, now = new float[width];
            int blank = tokens.Length - 1, last = blank, inThisStep = 0;
            StringBuilder word = new StringBuilder();
            double start = 0, end = 0;
            Action finish = delegate
            {
                if (word.Length > 0) words.Add(new EarWord { Text = word.ToString(), Start = start, End = end });
                word.Clear();
            };
            for (int t = 0; t < steps; )
            {
                if (said == null)
                {
                    LearningModelBinding d = new LearningModelBinding(decoder);
                    d.Bind(before[0], TensorInt32Bit.CreateFromArray(new long[] { 1, 1 }, new[] { last }));
                    d.Bind(before[1], TensorInt32Bit.CreateFromArray(new long[] { 1 }, new[] { 1 }));
                    d.Bind(before[2], TensorFloat.CreateFromArray(new long[] { 1, 1, state }, h));
                    d.Bind(before[3], TensorFloat.CreateFromArray(new long[] { 1, 1, state }, c));
                    using (Outputs o = new Outputs(decoder.Evaluate(d, "")))
                    {
                        said = Read((TensorFloat)o[after[0]]);
                        h = Read((TensorFloat)o[after[2]]);
                        c = Read((TensorFloat)o[after[3]]);
                    }
                }
                for (int i = 0; i < width; i++) now[i] = heard[i * steps + t];
                float[] scores;
                LearningModelBinding j = new LearningModelBinding(joiner);
                j.Bind(both[0], TensorFloat.CreateFromArray(new long[] { 1, width, 1 }, now));
                j.Bind(both[1], TensorFloat.CreateFromArray(new long[] { 1, state, 1 }, said));
                using (Outputs o = new Outputs(joiner.Evaluate(j, ""))) scores = Read((TensorFloat)o[joiner.Model.OutputFeatures[0].Name]);
                int token = Best(scores, 0, tokens.Length), skip = Best(scores, tokens.Length, scores.Length) - tokens.Length;
                if (token != blank)
                {
                    string piece = tokens[token];
                    if (piece[0] == '\u2581')
                    {
                        finish();
                        piece = piece.Substring(1);
                    }
                    if (word.Length == 0) start = t * Step;
                    word.Append(piece);
                    end = (t + Math.Max(1, skip)) * Step;
                    last = token;
                    said = null;
                    inThisStep++;
                }
                if (skip > 0) inThisStep = 0;
                else if (token == blank || inThisStep >= MostPerStep)
                {
                    inThisStep = 0;
                    skip = 1;
                }
                t += skip;
            }
            finish();
            return words;
        }

        static int Best(float[] scores, int from, int to)
        {
            int best = from;
            for (int i = from + 1; i < to; i++) if (scores[i] > scores[best]) best = i;
            return best;
        }

        /// <summary>What came out; it takes much memory, so it goes at once.</summary>
        sealed class Outputs : IDisposable
        {
            readonly IReadOnlyDictionary<string, object> all;

            public Outputs(LearningModelEvaluationResult result)
            {
                if (!result.Succeeded) throw new InvalidOperationException("Windows ML: " + result.ErrorStatus);
                all = result.Outputs;
            }

            public object this[string name] { get { return all[name]; } }

            public void Dispose()
            {
                foreach (object o in all.Values) Close(o);
            }
        }

        /// <summary>The Windows of 2020 has nothing to close there yet; then it is enough to let go of it.</summary>
        static void Close(object o)
        {
            IDisposable d = o as IDisposable;
            if (d != null) d.Dispose();
            else if (Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }

        static float[] Read(TensorFloat t)
        {
            object r = t.CreateReference();
            try
            {
                IntPtr place;
                uint size;
                ((IMemoryBufferByteAccess)r).GetBuffer(out place, out size);
                float[] values = new float[size / 4];
                Marshal.Copy(place, values, 0, values.Length);
                return values;
            }
            finally
            {
                Close(r);
            }
        }

        /// <summary>
        /// The sound as a picture, made exactly like the one that the model has learned with (NeMo): how loud each of 80
        /// pitches is, a hundred times a second.
        /// </summary>
        internal sealed class Mel
        {
            public const int Bands = 80;
            const int Hop = 160, Window = 400, Size = 512, Bins = Size / 2 + 1;

            readonly float[] window = new float[Size];
            readonly float[][] filters = new float[Bands][];
            readonly int[] first = new int[Bands], reversed = new int[Size];
            readonly double[] cos = new double[Size / 2], sin = new double[Size / 2];

            public Mel()
            {
                for (int i = 0; i < Window; i++) window[i + (Size - Window) / 2] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Window - 1)));
                for (int i = 0; i < Size / 2; i++)
                {
                    cos[i] = Math.Cos(2 * Math.PI * i / Size);
                    sin[i] = -Math.Sin(2 * Math.PI * i / Size);
                }
                for (int i = 0; i < Size; i++) for (int k = 0; k < 9; k++) if ((i & 1 << k) != 0) reversed[i] |= 1 << 8 - k;
                double top = ToMel(Rate / 2);
                for (int m = 0; m < Bands; m++)
                {
                    double a = ToHertz(top * m / (Bands + 1)), b = ToHertz(top * (m + 1) / (Bands + 1)), c = ToHertz(top * (m + 2) / (Bands + 1));
                    List<float> f = new List<float>();
                    first[m] = -1;
                    for (int k = 0; k < Bins; k++)
                    {
                        double hz = k * (double)Rate / Size, v = Math.Min((hz - a) / (b - a), (c - hz) / (c - b));
                        if (v <= 0) continue;
                        if (first[m] < 0) first[m] = k;
                        f.Add((float)(v * 2 / (c - a)));
                    }
                    filters[m] = f.ToArray();
                }
            }

            static double ToMel(double hz)
            {
                return hz < 1000 ? hz * 3 / 200 : 15 + Math.Log(hz / 1000) * 27 / Math.Log(6.4);
            }

            static double ToHertz(double mel)
            {
                return mel < 15 ? mel * 200 / 3 : 1000 * Math.Exp((mel - 15) * Math.Log(6.4) / 27);
            }

            /// <returns>One band after the other</returns>
            public float[] Of(float[] sound, out int frames)
            {
                int n = frames = sound.Length / Hop + 1;
                float[] picture = new float[Bands * n];
                double[] re = new double[Size], im = new double[Size];
                float[] power = new float[Bins];
                for (int t = 0; t < n; t++)
                {
                    int from = t * Hop - Size / 2;
                    for (int i = 0; i < Size; i++)
                    {
                        int at = from + i;
                        double x = at >= 0 && at < sound.Length ? sound[at] - (at > 0 ? 0.97 * sound[at - 1] : 0) : 0;
                        re[reversed[i]] = x * window[i];
                        im[i] = 0;
                    }
                    Transform(re, im);
                    for (int k = 0; k < Bins; k++) power[k] = (float)(re[k] * re[k] + im[k] * im[k]);
                    for (int m = 0; m < Bands; m++)
                    {
                        double sum = 0;
                        float[] f = filters[m];
                        for (int k = 0; k < f.Length; k++) sum += f[k] * power[first[m] + k];
                        picture[m * n + t] = (float)Math.Log(sum + 1.0 / (1 << 24));
                    }
                }
                // How loud somebody speaks, and into which microphone, does not matter: only what changes.
                for (int m = 0; m < Bands; m++)
                {
                    double sum = 0, off = 0;
                    for (int t = 0; t < n; t++) sum += picture[m * n + t];
                    double mean = sum / n;
                    for (int t = 0; t < n; t++) off += (picture[m * n + t] - mean) * (picture[m * n + t] - mean);
                    double spread = Math.Sqrt(off / Math.Max(1, n - 1)) + 1e-5;
                    for (int t = 0; t < n; t++) picture[m * n + t] = (float)((picture[m * n + t] - mean) / spread);
                }
                return picture;
            }

            void Transform(double[] re, double[] im)
            {
                for (int half = 1; half < Size; half *= 2)
                {
                    int turn = Size / 2 / half;
                    for (int begin = 0; begin < Size; begin += 2 * half)
                        for (int k = 0; k < half; k++)
                        {
                            int a = begin + k, b = a + half;
                            double c = cos[k * turn], s = sin[k * turn], x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                            re[b] = re[a] - x;
                            im[b] = im[a] - y;
                            re[a] += x;
                            im[a] += y;
                        }
                }
            }
        }
    }
}
