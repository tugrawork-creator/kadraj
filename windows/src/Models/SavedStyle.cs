using System;
using System.Collections.Generic;
using System.IO;
using Kadraj.App;
using Kadraj.Rendering;

namespace Kadraj.Models
{
    /// <summary>
    /// How a video looks: everything of a project that does not depend on the recording. The same as on the Mac
    /// (SavedStyle.swift), file included.
    /// </summary>
    sealed class SavedStyle : Model
    {
        public Guid Id = Guid.NewGuid();
        [Required] public string Name = "";
        public StyleSettings Style = new StyleSettings();
        public CameraStyle CameraStyle = new CameraStyle();
        public CursorStyle CursorStyle = new CursorStyle();
        public KeyStyle KeyStyle = new KeyStyle();
        public ZoomSettings ZoomSettings = new ZoomSettings();
        /// <summary>Null: there were none, and the ones of other videos stay as they are.</summary>
        public SubtitleStyle Subtitles;
        /// <summary>Whether the video that looked like this had a wide picture. Null: nobody has written it down.</summary>
        public bool? IsWide;
        /// <summary>The recording was cut so that nothing is left free beside it, which is a part of what it looked like.</summary>
        public bool IsFilled;

        /// <summary>What a project looks like right now.</summary>
        public static SavedStyle Of(Project p, string name)
        {
            SavedStyle s = new SavedStyle
            {
                Name = name, Style = Json.Copy(p.Style), CameraStyle = Json.Copy(p.CameraStyle), CursorStyle = Json.Copy(p.CursorStyle), KeyStyle = Json.Copy(p.KeyStyle),
                ZoomSettings = Json.Copy(p.ZoomSettings), Subtitles = p.Subtitles.Visible ? Json.Copy(p.Subtitles) : null, IsWide = Arrangement.IsWide(p),
                IsFilled = Arrangement.IsFilled(p)
            };
            // Off because there was no camera (see ApplyTo), which must not hide the camera of other recordings.
            if (!p.HasCameraVideo) s.CameraStyle.Visible = true;
            return s;
        }

        public void ApplyTo(Project p)
        {
            Project before = Json.Copy(p);
            bool wasWide = Arrangement.IsWide(p);
            p.Style = Json.Copy(Style);
            // The parts of the video that have layouts of their own keep them.
            Arrangement.Follow(p, wasWide);
            p.CameraStyle = CameraIn(p);
            p.CursorStyle = Json.Copy(CursorStyle);
            p.KeyStyle = Json.Copy(KeyStyle);
            p.ZoomSettings = Json.Copy(ZoomSettings);
            if (Subtitles != null) p.Subtitles = Json.Copy(Subtitles);
            if (!p.HasCameraVideo) p.CameraStyle.Visible = false;
            if (!IsFilled) return;
            // What filled its place before is not cut once more, but anew.
            Arrangement.KeepFilled(p, before);
            p.Crop = Arrangement.CropToCanvas(p) ?? p.Crop;
        }

        /// <summary>
        /// For a project that has the rest of this style already. With the aspect ratio "Auto" its picture may have another
        /// shape than the one that looked like this: then the camera is where there is room for it.
        /// </summary>
        CameraStyle CameraIn(Project p)
        {
            CameraStyle camera = Json.Copy(CameraStyle);
            bool isWide = Arrangement.IsWide(p);
            if (IsWide.HasValue && IsWide.Value != isWide) Arrangement.Turn(camera, isWide);
            return camera;
        }

        public bool Matches(Project p)
        {
            return Json.Same(Style, p.Style) && Json.Same(CursorStyle, p.CursorStyle) && Json.Same(KeyStyle, p.KeyStyle) && Json.Same(ZoomSettings, p.ZoomSettings)
                && (Subtitles == null || Json.Same(Subtitles, p.Subtitles)) && (!p.HasCameraVideo || Json.Same(CameraIn(p), p.CameraStyle));
        }

        static List<SavedStyle> builtIn;
        /// <summary>Where "Yalın" is among them: nothing but the recording itself.</summary>
        public const int Plain = 1;

        /// <summary>Those that come with Kadraj. They cannot be changed.</summary>
        public static List<SavedStyle> BuiltIn
        {
            get
            {
                if (builtIn != null) return builtIn;
                List<SavedStyle> all = new List<SavedStyle>();
                Add(all, "Varsayılan", delegate { });
                Add(all, "Yalın", delegate(SavedStyle s)
                {
                    s.Style.Background.Kind = BackgroundKind.None;
                    s.Style.Padding = s.Style.CornerRadius = s.Style.ShadowOpacity = 0;
                    s.CameraStyle.Shape = CameraShape.RoundedRect;
                    s.CameraStyle.Size = 0.22;
                    s.CameraStyle.Margin = 0.03;
                });
                Add(all, "Vitrin", delegate(SavedStyle s)
                {
                    s.Style.Background.GradientIndex = 16;
                    s.Style.Padding = 0.12;
                    s.Style.CornerRadius = 22;
                    s.Style.ShadowOpacity = 0.6;
                    s.Style.ShadowRadius = 60;
                    s.CameraStyle.BorderWidth = 5;
                });
                Add(all, "Stüdyo", delegate(SavedStyle s)
                {
                    s.Style.Background.Kind = BackgroundKind.Solid;
                    s.Style.Background.Solid = Rgba.Hex(0x14141A);
                    s.Style.Padding = 0.06;
                    s.Style.CornerRadius = 14;
                    s.CameraStyle.Shape = CameraShape.RoundedRect;
                    s.CameraStyle.Corner = ScreenCorner.BottomLeft;
                    s.CameraStyle.Size = 0.28;
                });
                Add(all, "Dikey", delegate(SavedStyle s)
                {
                    s.Style.Aspect = AspectRatio.Portrait9x16;
                    s.Style.Background.GradientIndex = 17;
                    s.Style.Padding = 0.05;
                    s.Style.CornerRadius = 20;
                    s.CameraStyle.Size = 0.42;
                    s.CameraStyle.Margin = 0.06;
                    s.CameraStyle.BorderWidth = 5;
                });
                Add(all, "Kare", delegate(SavedStyle s)
                {
                    s.Style.Aspect = AspectRatio.Square;
                    s.Style.Background.GradientIndex = 10;
                    s.Style.Padding = 0.07;
                    s.Style.CornerRadius = 20;
                    s.Style.ShadowOpacity = 0.35;
                    s.CameraStyle.Size = 0.3;
                });
                // New ones come last: their place is their number, which the choice for new recordings is saved with.
                Add(all, "Yan Yana", delegate(SavedStyle s)
                {
                    s.Style.Aspect = AspectRatio.Landscape16x9;
                    s.Style.Background.GradientIndex = 6;
                    s.Style.Padding = 0.05;
                    s.Style.CornerRadius = 22;
                    s.CameraStyle.Layout = LayoutKind.Split;
                });
                Add(all, "Alt Alta", delegate(SavedStyle s)
                {
                    s.Style.Aspect = AspectRatio.Portrait9x16;
                    s.Style.Background.GradientIndex = 12;
                    s.Style.Padding = 0.05;
                    s.Style.CornerRadius = 26;
                    s.CameraStyle.Layout = LayoutKind.Split;
                    s.CameraStyle.Side = CameraSide.Bottom;
                });
                return builtIn = all;
            }
        }

        static void Add(List<SavedStyle> all, string name, Action<SavedStyle> change)
        {
            SavedStyle s = new SavedStyle { Id = new Guid(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)(all.Count + 1)), Name = Text.Get(name) };
            change(s);
            all.Add(s);
        }
    }

    /// <summary>The looks that the user has saved, in %APPDATA%\Kadraj\styles.json. They can be read on any thread.</summary>
    sealed class SavedStyles
    {
        sealed class Content : Model
        {
            public int FormatVersion = 1;
            public List<SavedStyle> Styles = new List<SavedStyle>();
            /// <summary>The look of new recordings; null = as always</summary>
            public Guid? Standard;
        }

        static readonly Lazy<SavedStyles> shared = new Lazy<SavedStyles>(delegate { return new SavedStyles(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Settings.FileName)), "styles.json")); });
        public static SavedStyles Shared { get { return shared.Value; } }

        readonly string file;
        /// <summary>Never changed in place.</summary>
        volatile Content content = new Content();
        bool isDamaged;

        /// <summary>On the thread of the interface.</summary>
        public event Action Changed;

        public SavedStyles(string file)
        {
            this.file = file;
            try
            {
                if (File.Exists(file)) content = Json.To<Content>(Json.Parse(File.ReadAllText(file))) ?? content;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException)
            {
                isDamaged = true;
            }
        }

        public IList<SavedStyle> All { get { return content.Styles.AsReadOnly(); } }

        /// <summary>Null = nothing special</summary>
        public SavedStyle Standard
        {
            get
            {
                Content c = content;
                if (!c.Standard.HasValue) return null;
                Predicate<SavedStyle> isIt = delegate(SavedStyle s) { return s.Id == c.Standard.Value; };
                return c.Styles.Find(isIt) ?? SavedStyle.BuiltIn.Find(isIt);
            }
        }

        public bool IsStandard(SavedStyle s)
        {
            SavedStyle standard = Standard;
            return standard == null ? s.Id == SavedStyle.BuiltIn[0].Id : s.Id == standard.Id;
        }

        public void SetStandard(SavedStyle s)
        {
            Change(delegate(Content c) { c.Standard = s.Id; });
        }

        public void Add(SavedStyle s)
        {
            Change(delegate(Content c) { c.Styles.Add(s); });
        }

        /// <summary>The look of this project under the old name.</summary>
        public void Replace(Guid id, Project p)
        {
            Change(delegate(Content c)
            {
                int i = c.Styles.FindIndex(delegate(SavedStyle s) { return s.Id == id; });
                if (i < 0) return;
                SavedStyle now = SavedStyle.Of(p, c.Styles[i].Name);
                now.Id = id;
                // Nobody has seen a camera there, so its look stays as it was.
                if (!p.HasCameraVideo)
                {
                    now.CameraStyle = c.Styles[i].CameraStyle;
                    now.IsWide = c.Styles[i].IsWide;
                }
                c.Styles[i] = now;
            });
        }

        public void Rename(Guid id, string name)
        {
            Change(delegate(Content c)
            {
                SavedStyle s = c.Styles.Find(delegate(SavedStyle x) { return x.Id == id; });
                if (s != null && name.Trim().Length > 0) s.Name = name.Trim();
            });
        }

        public void Delete(Guid id)
        {
            Change(delegate(Content c)
            {
                c.Styles.RemoveAll(delegate(SavedStyle s) { return s.Id == id; });
                if (c.Standard == id) c.Standard = null;
            });
        }

        /// <summary>Throws what the file system has to say if it cannot be saved; then nothing has changed.</summary>
        void Change(Action<Content> change)
        {
            Content next = Json.Copy(content);
            change(next);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            // Somebody may want to repair what we could not read.
            if (isDamaged) File.Copy(file, file + ".bak", true);
            isDamaged = false;
            Files.WriteSafely(file, Json.Write(Json.From(next)));
            content = next;
            if (Changed != null) Changed();
        }
    }
}
