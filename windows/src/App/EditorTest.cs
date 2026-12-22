using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shell;
using Kadraj.Design;
using Kadraj.Editor;
using Kadraj.Library;
using Kadraj.Models;
using Kadraj.Rendering;

namespace Kadraj.App
{
    /// <summary>The editor, beyond the edge of the desktop.</summary>
    static partial class UiTest
    {
        /// <summary>A part of a window with the margin around it, also what one would have to scroll to, on a dark ground.</summary>
        static void ShootPart(FrameworkElement element, string name, double scale = 1)
        {
            element.UpdateLayout();
            Vector at = VisualTreeHelper.GetOffset(element);
            Thickness m = element.Margin;
            double width = element.ActualWidth + m.Left + m.Right, height = element.ActualHeight + m.Top + m.Bottom;
            Border ground = new Border
            {
                Width = width, Height = height, Background = Theme.Brush(0xFF1F1F1F),
                Child = new System.Windows.Shapes.Rectangle
                {
                    Fill = new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(at.X - m.Left, at.Y - m.Top, width, height), Stretch = Stretch.None }
                }
            };
            Shoot(Laid(ground), name, scale);
        }

        static void ShootPage(EditorWindow w, string name)
        {
            Wait(120);
            InspectorPage page = w.Inspector.Page as InspectorPage;
            ShootPart(page != null ? (FrameworkElement)page.Content : w.Inspector.Page, "tab-" + name);
        }

        /// <summary>The panel of the timeline alone, large enough to see every line of it.</summary>
        static void ShootTimeline(EditorWindow w, string name)
        {
            Wait(120);
            ShootPart((FrameworkElement)w.Timeline.Parent, "timeline-" + name, 2);
        }

        /// <summary>What the mouse would be over there.</summary>
        static void Hover(EditorWindow w, PartKind kind, double time)
        {
            Tracks tracks = w.Timeline.Tracks;
            tracks.Hover(new Point(tracks.X(time), tracks.MiddleOf(kind)));
        }

        /// <summary>A menu as it looks when it is opened from the editor: it takes its colours then.</summary>
        static void ShootMenu(ContextMenu menu, string name)
        {
            menu.Resources.MergedDictionaries.Add(Theme.Studio);
            Shoot(Laid(menu), "menu-" + name, 2);
        }

        /// <summary>What a button, a field or a slider is called, or what a text says.</summary>
        static string NameOf(FrameworkElement e)
        {
            return e is TextBlock ? ((TextBlock)e).Text : AutomationProperties.GetName(e);
        }

        /// <summary>The mouse gets to it. Beside the tools in the title bar one takes hold of the window.</summary>
        static bool IsReached(EditorWindow w, FrameworkElement e, Rect r)
        {
            UIElement hit = w.InputHitTest(new Point(r.Left + r.Width / 2, r.Top + r.Height / 2)) as UIElement;
            return hit != null && (hit == e || e.IsAncestorOf(hit)) && WindowChrome.GetIsHitTestVisibleInChrome(hit);
        }

        /// <summary>
        /// The first thing outside of the inspector that lies over something else, reaches too far or is cut off, or a tool
        /// in the title bar that the mouse does not get to. Null: there is none.
        /// </summary>
        static string Collision(EditorWindow w)
        {
            double border = w.Inspector.TranslatePoint(new Point(), w).X, below = w.Preview.TranslatePoint(new Point(), w).Y;
            List<FrameworkElement> parts = new List<FrameworkElement>();
            List<Rect> places = new List<Rect>();
            foreach (FrameworkElement e in All<FrameworkElement>(w))
            {
                if (!e.IsVisible || !(e is ButtonBase || e is TextBoxBase || e is ValueSlider || e is TextBlock)) continue;
                if (w.Inspector.IsAncestorOf(e) || parts.Exists(p => p.IsAncestorOf(e))) continue;
                Rect r = e.TransformToAncestor(w).TransformBounds(new Rect(e.RenderSize));
                if (r.Width < 1 || r.Height < 1) continue;
                string name = NameOf(e);
                if (LayoutInformation.GetLayoutClip(e) != null) return name + " kesik";
                if (r.Left < 0 || r.Right > (r.Top < below ? w.ActualWidth : border)) return name + " dışarıda";
                if (r.Top < below && e is Control && e.IsEnabled && !IsReached(w, e, r)) return name + " fareyi almıyor";
                Rect inner = r;
                inner.Inflate(-0.6, -0.6);
                int other = places.FindIndex(p => p.IntersectsWith(inner));
                if (other >= 0) return name + " ile " + NameOf(parts[other]) + " üst üste";
                parts.Add(e);
                places.Add(r);
            }
            return null;
        }

        /// <summary>In every width that the window can have everything finds its place.</summary>
        static void WidthCheck(EditorWindow w, string state)
        {
            string problem = null;
            int width = 1000;
            for (; width <= 1600 && problem == null; width += 6)
            {
                w.Width = width;
                Wait(1);
                w.UpdateLayout();
                problem = Collision(w);
            }
            Check(problem == null, "her genişlikte her şey yerinde (" + state + ")" + (problem == null ? "" : ": " + (width - 6) + ", " + problem));
        }

        /// <summary>The window on displays of other sizes, with every track that there can be.</summary>
        static void SizeShots(EditorWindow w)
        {
            EditorModel m = w.Model;
            WidthCheck(w, "düzenlerken");
            m.IsCropping = true;
            WidthCheck(w, "kırparken");
            m.IsCropping = false;
            AspectRatio shape = m.Project.Style.Aspect;
            m.SetAspect(AspectRatio.Portrait9x16);
            m.IsCropping = true;
            WidthCheck(w, "dikey videoda kırparken");
            m.IsCropping = false;
            m.SetAspect(shape);
            w.Width = 1920;
            w.Height = 1040;
            Wait(600);
            Shoot(w, "editor-large");
            foreach (bool isFull in new[] { false, true })
            {
                if (isFull) m.Update("a", delegate(Project p)
                {
                    LayoutPart part = Arrangement.Like(p.CameraStyle, LayoutKind.Split, true);
                    part.Start = 5;
                    part.End = 7;
                    p.Layouts.Add(part);
                    p.Masks.Add(new Mask { Start = 2.6, End = 4.4, Width = 0.2, Height = 0.1 });
                });
                w.Width = 1536;
                w.Height = 816;
                Wait(600);
                Shoot(w, isFull ? "editor-laptop-full" : "editor-laptop");
                w.Width = 1000;
                w.Height = 640;
                Wait(600);
                Shoot(w, isFull ? "editor-small-full" : "editor-small-plain");
            }
            // A strong zoom in a small picture: what is said about it needs a place beside it.
            m.AddZoom(6);
            Guid id = m.SelectedZoom.Id;
            m.UpdateZoom(id, z => z.Scale = 4);
            m.UpdateZoom(id, z => z.Focus = ZoomFocus.At(0.2, 0.75));
            Wait(400);
            Shoot(w, "editor-small-strong");
            m.DeleteZoom(id);
            m.Update("a", delegate(Project p)
            {
                p.Layouts.Clear();
                p.Masks.Clear();
            });
            m.Selection = null;
            w.Width = 1400;
            w.Height = 900;
            Wait(300);
        }

        /// <summary>The timeline in all its states. Leaves the project as it was.</summary>
        static void TimelineShots(EditorWindow w)
        {
            EditorModel m = w.Model;
            Tracks tracks = w.Timeline.Tracks;
            List<Clip> clips = m.Project.Clips;
            List<Zoom> zooms = m.Project.Zooms;
            m.Selection = null;
            m.Seek(0);
            ShootTimeline(w, "start");
            m.Seek(m.Duration);
            ShootTimeline(w, "end");
            m.Seek(5.1);
            Hover(w, PartKind.Zoom, 6.2);
            ShootTimeline(w, "hover");
            Hover(w, PartKind.Clip, 3);
            ShootTimeline(w, "hover-clip");
            tracks.Hover(new Point(-1, -1));
            w.Timeline.SetScale(300, 7.4, tracks.ActualWidth / 2);
            ShootTimeline(w, "near");
            // Nobody has looked for them: this is only what it would look like.
            List<IdlePart> idle = new List<IdlePart>();
            foreach (double[] each in new[] { new[] { 4.4, 5.6 }, new[] { 8.4, 9.7 }, new[] { 11.4, 12 } }) idle.Add(new IdlePart { Start = each[0], End = each[1] });
            typeof(IdleParts).GetProperty("Parts").SetValue(m.Idle, idle, null);
            w.Timeline.Fit();
            ShootTimeline(w, "idle");
            typeof(IdleParts).GetProperty("Parts").SetValue(m.Idle, null, null);
            m.Update("a", delegate(Project p)
            {
                p.Clips = new List<Clip>
                {
                    new Clip { SourceStart = 0, SourceEnd = 3 }, new Clip { SourceStart = 3, SourceEnd = 7, Speed = 2 }, new Clip { SourceStart = 7, SourceEnd = 7.4 },
                    new Clip { SourceStart = 7.4, SourceEnd = 8, Speed = 1.5 }, new Clip { SourceStart = 8.2, SourceEnd = 12 }
                };
                p.Zooms = new List<Zoom>
                {
                    new Zoom { Start = 0.3, End = 0.7, IsAuto = true }, new Zoom { Start = 0.7, End = 1.5, Scale = 1.8, Focus = ZoomFocus.At(0.4, 0.4) },
                    new Zoom { Start = 1.5, End = 4.2, Scale = 2.4, IsAuto = true }, new Zoom { Start = 8.4, End = 10.4, Scale = 1.8, Focus = ZoomFocus.At(0.4, 0.4) }
                };
                foreach (LayoutKind kind in Enum.GetValues(typeof(LayoutKind)))
                {
                    LayoutPart part = Arrangement.Like(p.CameraStyle, kind, true);
                    part.Start = 0.4 + (int)kind * 2.2;
                    part.End = part.Start + (kind == LayoutKind.Bubble ? 0.5 : 2);
                    p.Layouts.Add(part);
                }
                p.Masks.Add(new Mask { Start = 0.2, End = 0.8, Width = 0.2, Height = 0.1 });
                p.Masks.Add(new Mask { Start = 2.6, End = 6.2, Width = 0.2, Height = 0.1, Kind = MaskKind.Pixelate });
            });
            w.Timeline.Fit();
            m.Selection = new Part(PartKind.Clip, m.Project.Clips[1].Id);
            ShootTimeline(w, "clips");
            m.Selection = new Part(PartKind.Zoom, m.Project.Zooms[1].Id);
            ShootTimeline(w, "zooms");
            m.SelectLayout(m.Project.Layouts[1].Id);
            ShootTimeline(w, "layouts");
            m.SelectMask(m.Project.Masks[0].Id);
            ShootTimeline(w, "masks");
            m.Update("a", delegate(Project p)
            {
                p.Clips = clips;
                p.Zooms = new List<Zoom>();
                p.Layouts.Clear();
                p.Masks.Clear();
            });
            m.Selection = null;
            w.Timeline.Fit();
            ShootTimeline(w, "empty");
            m.Update("a", p => p.Zooms = zooms);

            // On the ruler: a flag stands for its very moment, and the plate does not jump when it is taken hold of.
            double mark = m.Marks[0];
            foreach (double beside in new[] { 9, 40 })
            {
                m.Seek(2);
                tracks.Press(new Point(tracks.X(mark) + beside, 8));
                tracks.Release();
                Check(m.Time == mark, (beside < 13 ? "bayrağa" : "bayrağın adına") + " basınca tam o ana gidildi");
            }
            ShootTimeline(w, "mark");
            tracks.Press(new Point(tracks.X(mark) - 20, 8));
            Check(m.Time == mark, "zaman plakasını tutunca zaman sıçramadı");
            tracks.Drag(new Point(tracks.X(mark) - 20 - tracks.Scale, 8));
            tracks.Release();
            Check(Near(m.Time, mark - 1, 0.02), "plaka fareyle birlikte gitti: " + m.Time.ToString("0.00"));
            m.Seek(5.1);
        }

        /// <summary>Presses, drags in a few steps and lets go.</summary>
        static void Pull(PreviewOverlay overlay, Point from, Point to, Action before = null)
        {
            overlay.Press(from);
            for (int i = 1; i <= 5; i++) overlay.Drag(from + (to - from) * i / 5);
            Wait(300);
            if (before != null) before();
            overlay.Release();
            Wait(50);
        }

        /// <summary>The corners over the picture, and what pulling them does. Leaves the project as it was.</summary>
        static void HandleShots(EditorWindow w)
        {
            EditorModel m = w.Model;
            BubbleOverlay bubble = w.Preview.Bubble;
            CameraStyle camera = m.Project.CameraStyle;
            m.Selection = null;
            bubble.IsOffered = true;
            Wait(400);
            Shoot(w, "editor-bubble");
            bubble.IsOffered = false;

            Rect r = bubble.Bubble.Value;
            Pull(bubble, r.TopLeft, r.TopLeft - new Vector(50, 50), () => Shoot(w, "editor-bubble-pulled"));
            Rect now = bubble.Bubble.Value;
            Check(m.Project.CameraStyle.Size > 0.24 && Near(now.Right, r.Right, 1.5) && Near(now.Bottom, r.Bottom, 1.5) && Near(now.Left, r.Left - 50, 3),
                "kamera köşesinden büyütüldü, yerinde kaldı: " + m.Project.CameraStyle.Size.ToString("0.000"));
            Check(m.Project.CameraStyle.Place == null && m.Project.CameraStyle.Corner == ScreenCorner.BottomRight, "hâlâ aynı köşede");
            m.Undo();
            Check(m.Project.CameraStyle.Size == camera.Size, "tek adımda geri alındı");
            m.Update("a", p => Arrangement.SetPlace(p.CameraStyle, new Vec(0.3, 0.4)));
            r = bubble.Bubble.Value;
            Pull(bubble, r.BottomRight, r.BottomRight + new Vector(40, 40));
            now = bubble.Bubble.Value;
            Check(Near(now.Left, r.Left, 1.5) && Near(now.Top, r.Top, 1.5) && Near(now.Right, r.Right + 40, 3), "boşta duran kamerada karşı köşe yerinde kaldı");
            m.Update("a", p => Arrangement.SetPlace(p.CameraStyle, new Vec(0.5, 0.5)));
            r = bubble.Bubble.Value;
            Pull(bubble, r.TopRight, r.TopRight + new Vector(-20, 20));
            now = bubble.Bubble.Value;
            Check(Near(now.Left + now.Right, r.Left + r.Right, 3) && Near(now.Right, r.Right - 20, 3), "ortadaki kamera ortada kaldı");
            Pull(bubble, new Point(now.X + now.Width / 2, now.Y + now.Height / 2), new Point(bubble.ActualWidth / 2 + 4, bubble.ActualHeight * 0.3), () => Shoot(w, "editor-bubble-moved"));
            m.Update("a", p => p.CameraStyle = camera);

            m.AddZoom(6);
            Guid id = m.SelectedZoom.Id;
            m.UpdateZoom(id, z => z.Focus = ZoomFocus.At(0.5, 0.5));
            m.UpdateZoom(id, z => z.Scale = 2);
            Wait(300);
            FocusOverlay focus = w.Preview.ZoomFrame;
            Rect view = focus.FrameIn(focus.RenderSize).Value;
            Point to = view.BottomRight - new Vector(view.Width / 8, view.Height / 8);
            Pull(focus, view.BottomRight, to, () => Shoot(w, "editor-zoom-pulled"));
            now = focus.FrameIn(focus.RenderSize).Value;
            Check(m.ZoomOf(id).Scale > 2.3 && Near(now.Right, to.X, 6) && Near(now.Bottom, to.Y, 6), "zoom köşesinden çekilince güçlendi: " + m.ZoomOf(id).Scale.ToString("0.00"));
            to = new Point(now.X + now.Width / 2 + 20, now.Y + now.Height / 2 + 10);
            Pull(focus, new Point(to.X - 1, to.Y), to);
            Check(focus.InputHitTest(to) == focus && m.ZoomOf(id).Focus.X > 0.5 && m.ZoomOf(id).Scale > 2.3, "çerçevenin içine tıklayınca odak oraya geldi");
            m.DeleteZoom(id);
        }

        static EditorWindow OpenFirst(Predicate<Project> match)
        {
            Project p = ProjectStore.Shared.Projects.Find(match);
            if (p == null) throw new InvalidOperationException("Kütüphanede uygun kayıt yok");
            KadrajApp.OpenEditor(p);
            return Open<EditorWindow>();
        }

        /// <summary>Other layouts, for the whole video and for parts of it.</summary>
        static void LayoutShots(EditorWindow w)
        {
            EditorModel m = w.Model;
            m.Update("a", p => Arrangement.Become(p.CameraStyle, LayoutKind.Split, true));
            m.Update("a", p => p.CameraStyle.BorderWidth = 0);
            ShootPage(w, "camera-split");
            Wait(400);
            Shoot(w, "editor-split");
            m.Update("a", p => p.CameraStyle.Layout = LayoutKind.Screen);
            ShootPage(w, "camera-hidden");
            m.Update("a", delegate(Project p)
            {
                p.CameraStyle.Layout = LayoutKind.Bubble;
                p.Masks.Add(new Mask { Start = 1, End = 3, Width = 0.2, Height = 0.1 });
                foreach (LayoutKind kind in Enum.GetValues(typeof(LayoutKind)))
                {
                    LayoutPart part = Arrangement.Like(p.CameraStyle, kind, true);
                    part.Start = 1 + (int)kind * 1.6;
                    part.End = part.Start + 1.3;
                    if (kind == LayoutKind.Bubble) Arrangement.SetPlace(part, new Vec(0.5, 0.2));
                    p.Layouts.Add(part);
                }
            });
            m.SelectLayout(m.Project.Layouts[0].Id);
            ShootPage(w, "camera-part");
            Wait(400);
            Shoot(w, "editor-layouts");
            m.Selection = null;
            m.Update("a", delegate(Project p)
            {
                p.Layouts.Clear();
                p.Masks.Clear();
            });
        }

        /// <summary>"--ui-editor": opens a recording of the library and takes pictures of everything.</summary>
        public static int EditorShots(string output)
        {
            Start(output);
            long begin = Capture.RecordingClock.Now;
            EditorWindow w = OpenFirst(p => p.HasCameraVideo);
            Console.WriteLine("pencere     " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            WaitFor(() => !w.Player.IsLoading, 20000);
            Console.WriteLine("ilk kare    " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            if (w.Player.LoadError != null) Console.WriteLine(w.Player.LoadError);
            WaitFor(() => w.Thumbnails.IsComplete, 20000);
            Console.WriteLine("küçük kareler " + (Capture.RecordingClock.Now - begin) / 10000 + " ms");
            Reset(w.Model);
            w.Model.Seek(5.1);
            Wait(900);
            Shoot(w, "editor");
            TimelineShots(w);
            HandleShots(w);
            ShootMenu(w.BuildAspects(), "aspects");
            ShootMenu(w.Timeline.BuildAutoMenu(), "auto");
            ShootMenu(w.Timeline.Tracks.MenuFor(new Part(PartKind.Zoom, w.Model.Project.Zooms[0].Id)), "zoom");
            SizeShots(w);
            foreach (InspectorTab tab in Enum.GetValues(typeof(InspectorTab)))
            {
                w.Inspector.Tab = tab;
                ShootPage(w, tab.ToString().ToLowerInvariant());
            }
            EditorModel m = w.Model;

            w.Inspector.Tab = InspectorTab.Background;
            m.Update("a", p => p.Style.Background.Kind = BackgroundKind.Solid);
            ShootPage(w, "background-solid");
            m.Update("a", p => p.Style.Background.Kind = BackgroundKind.Image);
            ShootPage(w, "background-nothing");
            m.Update("a", p => p.Style.Background.ImagePath = System.IO.Path.Combine(m.Folder, "thumbnail.jpg"));
            Wait(400);
            ShootPage(w, "background-image");
            m.Update("a", p => p.Style.Background.ImageBlur = 24);
            Wait(400);
            Shoot(w, "editor-image");
            m.Update("a", p => p.Style.Background = new BackgroundStyle { Kind = BackgroundKind.Video });
            Wait(400);
            ShootPage(w, "background-filled");
            Shoot(w, "editor-filled");
            m.Update("a", p => p.Style.Background = new BackgroundStyle { GradientIndex = 16, Grain = 0.5 });
            m.Update("a", p => p.CameraStyle.Shape = CameraShape.RoundedRect);
            m.Update("a", p => p.CameraStyle.BorderWidth = 4);
            w.Inspector.Tab = InspectorTab.Camera;
            ShootPage(w, "camera-rounded");

            LayoutShots(w);

            // The second zoom of a real recording; the sample of --make-sample has only one.
            if (m.Project.Zooms.Count == 0) m.AddZoom(8);
            Guid zoom = m.Project.Zooms[Math.Min(1, m.Project.Zooms.Count - 1)].Id;
            m.Selection = new Part(PartKind.Zoom, zoom);
            ShootPage(w, "zoom-auto");
            m.UpdateZoom(zoom, z => z.Focus = ZoomFocus.At(0.3, 0.35));
            ShootPage(w, "zoom-manual");
            Wait(400);
            Shoot(w, "editor-zoom");
            m.Seek(3);
            m.AddMask(3);
            ShootPage(w, "mask-selected");
            Wait(400);
            Shoot(w, "editor-mask");
            m.UpdateMask(m.Project.Masks[0].Id, k => k.Kind = MaskKind.Pixelate);
            m.Selection = null;
            Wait(500);
            Shoot(w, "editor-pixelated");
            m.Seek(6.4);
            m.Split();
            m.Selection = new Part(PartKind.Clip, m.Project.Clips[0].Id);
            m.SetSpeed(m.Project.Clips[0].Id, 2);
            ShootPage(w, "clip-selected");
            m.IsCropping = true;
            Wait(600);
            Shoot(w, "editor-crop");
            w.Preview.CropFrame.Area = new Rendering.Area(0.1, 0.15, 0.6, 0.8);
            Wait(100);
            Shoot(w, "editor-crop-2");
            w.Preview.ApplyCrop();
            m.Selection = null;
            w.Inspector.Tab = InspectorTab.Background;
            Wait(600);
            Shoot(w, "editor-cropped");
            m.IsChoosingFace = true;
            Wait(600);
            Shoot(w, "editor-face");
            w.Preview.CancelCrop();
            Wait(300);
            // Something went wrong while a picture was made: said over the last good one, and not where a hint is.
            foreach (Part part in new[] { new Part(PartKind.Clip, m.Project.Clips[0].Id), new Part(PartKind.Zoom, zoom) })
            {
                typeof(PreviewPlayer).GetProperty("Issue").SetValue(w.Player, Text.Format("Önizleme güncellenemedi: %@", "0x887A0005"), null);
                m.Selection = part;
                Shoot(w, part.Kind == PartKind.Clip ? "editor-issue" : "editor-issue-zoom");
            }
            m.Selection = null;

            w.Width = 1100;
            w.Height = 650;
            Wait(600);
            Shoot(w, "editor-low");
            w.Width = 1000;
            w.Height = 640;
            Wait(600);
            Shoot(w, "editor-small");
            m.IsCropping = true;
            Wait(600);
            Shoot(w, "editor-small-crop");
            m.IsCropping = false;
            m.Selection = new Part(PartKind.Zoom, zoom);
            m.Seek(m.ZoomOf(zoom).Start + 1);
            Wait(600);
            Shoot(w, "editor-small-zoom");
            m.Selection = null;
            ExportShots(w);
            w.Close();
            Wait(300);

            // While it is being read, and a recording whose picture is gone.
            w = OpenFirst(p => p.HasCameraVideo);
            Shoot(w, "editor-loading");
            WaitFor(() => !w.Player.IsLoading, 20000);
            string folder = w.Model.Folder;
            w.Close();
            Wait(300);
            string video = System.IO.Path.Combine(folder, "screen.mp4");
            System.IO.File.Move(video, video + ".away");
            try
            {
                w = OpenFirst(p => p.HasCameraVideo);
                WaitFor(() => w.Player.LoadError != null, 20000);
                Wait(200);
                Shoot(w, "editor-failure");
                w.Close();
                Wait(300);
            }
            finally
            {
                System.IO.File.Move(video + ".away", video);
            }
            return problems == 0 ? 0 : 1;
        }
    }
}
