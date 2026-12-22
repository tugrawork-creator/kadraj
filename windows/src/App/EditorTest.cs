using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

            w.Width = 1000;
            w.Height = 640;
            Wait(600);
            Shoot(w, "editor-small");
            w.OpenExport();
            Wait(700);
            Shoot(w, "export-small");
            w.Width = 1400;
            w.Height = 900;
            Wait(400);
            Shoot(w, "export");
            w.Export.Escape();
            w.Close();
            Wait(300);
            return 0;
        }
    }
}
