using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Kadraj.Capture;
using Kadraj.Design;
using Kadraj.Interop;

namespace Kadraj.Recorder
{
    /// <summary>
    /// What the displays and windows look like that can be recorded. The recorder window has the pictures taken when it opens
    /// or comes to the front again, and never in between: nobody watches the desktop here. They stay in memory.
    /// </summary>
    sealed class SourceViews
    {
        /// <summary>Tests put their own in. Without that they get no pictures: what is on the desktop is not for them.</summary>
        public static Func<CaptureSource, int, BitmapSource> Painter;

        /// <summary>The longer side of a picture, in points.</summary>
        const int OfDisplays = 1600, OfWindows = 640;
        /// <summary>How long a program may take to draw its window, in milliseconds.</summary>
        const int Patience = 1500;

        readonly Dictionary<string, BitmapSource> ofDisplays = new Dictionary<string, BitmapSource>(), ofWindows = new Dictionary<string, BitmapSource>();
        List<CaptureSource> wanted;
        bool isTaking, isClosed;

        /// <summary>There is a picture of this one now, or a newer one.</summary>
        public event Action<CaptureSource> Arrived;

        /// <summary>Null as long as there is none.</summary>
        public BitmapSource Of(CaptureSource source)
        {
            BitmapSource picture;
            return source != null && With(source).TryGetValue(Key(source), out picture) ? picture : null;
        }

        Dictionary<string, BitmapSource> With(CaptureSource s)
        {
            return s.IsWindow ? ofWindows : ofDisplays;
        }

        static string Key(CaptureSource s)
        {
            return s.IsWindow ? s.Handle.ToString() : s.Device;
        }

        /// <summary>Takes pictures of all these, displays first. What an earlier call still had to do is dropped.</summary>
        public async void Take(IEnumerable<CaptureSource> sources)
        {
            if (isClosed) return;
            wanted = new List<CaptureSource>(sources);
            // Nothing but windows: these are all there are. Those that have been closed never come back, a new one has another number.
            if (wanted.TrueForAll(delegate(CaptureSource s) { return s.IsWindow; }))
                foreach (string key in new List<string>(ofWindows.Keys))
                    if (!wanted.Exists(delegate(CaptureSource s) { return Key(s) == key; })) ofWindows.Remove(key);
            if (isTaking) return;
            isTaking = true;
            try
            {
                while (wanted != null)
                {
                    List<CaptureSource> all = wanted;
                    wanted = null;
                    await TakeDisplays(all.FindAll(delegate(CaptureSource s) { return !s.IsWindow; }));
                    foreach (CaptureSource s in all)
                    {
                        if (wanted != null || isClosed) break;
                        if (s.IsWindow) await TakeWindow(s);
                    }
                }
            }
            finally
            {
                isTaking = false;
            }
        }

        public void Close()
        {
            isClosed = true;
            wanted = null;
            ofDisplays.Clear();
            ofWindows.Clear();
        }

        /// <summary>Without the windows of Kadraj, which are gone as well when the recording begins.</summary>
        async Task TakeDisplays(List<CaptureSource> displays)
        {
            if (displays.Count == 0) return;
            Dictionary<CaptureSource, BitmapSource> taken = new Dictionary<CaptureSource, BitmapSource>();
            List<IntPtr> own = new List<IntPtr>();
            if (Painter == null && !KadrajWindow.IsTest)
                foreach (Window w in Application.Current.Windows)
                    if (w is KadrajWindow && !(w is Dialog) && w.IsVisible && w.WindowState != WindowState.Minimized) own.Add(new WindowInteropHelper(w).Handle);
            foreach (IntPtr window in own) Desktop.HideFromCapture(window);
            try
            {
                await Task.Run(delegate
                {
                    if (own.Count > 0) SourcePictures.WaitForDesktop();
                    foreach (CaptureSource s in displays) taken[s] = Paint(s, OfDisplays);
                });
            }
            finally
            {
                foreach (IntPtr window in own) Desktop.ShowToCapture(window);
            }
            foreach (CaptureSource s in displays) Keep(s, taken[s]);
        }

        async Task TakeWindow(CaptureSource source)
        {
            Task<BitmapSource> painting = Task.Run(delegate { return Paint(source, OfWindows); });
            // A program that hangs keeps its thread until it answers. The others do not wait for it.
            await Task.WhenAny(painting, Task.Delay(Patience));
            if (painting.Status == TaskStatus.RanToCompletion) Keep(source, painting.Result);
        }

        static BitmapSource Paint(CaptureSource source, int longest)
        {
            if (Painter != null) return Painter(source, longest);
            return KadrajWindow.IsTest ? null : SourcePictures.Of(source, longest);
        }

        void Keep(CaptureSource source, BitmapSource picture)
        {
            if (isClosed || picture == null) return;
            With(source)[Key(source)] = picture;
            if (Arrived != null) Arrived(source);
        }
    }
}
