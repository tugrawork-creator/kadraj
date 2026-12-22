using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.Design;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>Goes through a window, or a part of it, with the Tab key: whatever has the keyboard has its ring, and nothing cuts that off.</summary>
        static void RingsAreWhole(Window w, FrameworkElement part, string where)
        {
            InputDevice device = InputManager.Current.MostRecentInputDevice;
            IInputElement before = Keyboard.FocusedElement;
            int stops = 0, rings = 0;
            string wrong = "";
            HashSet<DependencyObject> seen = new HashSet<DependencyObject>();
            Use(Keyboard.PrimaryDevice);
            part.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            for (FrameworkElement now = Keyboard.FocusedElement as FrameworkElement; now != null && (part == w || part.IsAncestorOf(now)) && seen.Add(now) && stops < 150; now = Keyboard.FocusedElement as FrameworkElement)
            {
                stops++;
                // Rings are made, and pages scroll, when nothing else is to be done.
                Wait(20);
                w.UpdateLayout();
                Adorner ring = RingNow();
                if (ring != null && ring.AdornedElement == now)
                {
                    rings++;
                    string cut = CutOff(ring);
                    if (cut != "") wrong += "\n         " + now.GetType().Name + " \"" + TextOf(now) + "\": " + cut;
                }
                // Those without a style draw it themselves.
                else if (now.FocusVisualStyle != null) wrong += "\n         " + now.GetType().Name + " \"" + TextOf(now) + "\": halkası yok";
                Use(Keyboard.PrimaryDevice);
                now.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            // The window has to see that this focus does not come from the keys.
            Use(device);
            Keyboard.ClearFocus();
            if (before != null) before.Focus();
            Check(rings > 0 && wrong == "", where + ": sekme tuşuyla " + stops + " durak, " + rings + " halkanın hiçbiri kesik değil" + wrong);
        }

        /// <summary>The ring that WPF draws around what has the keyboard, if that was reached with the keyboard.</summary>
        static Adorner RingNow()
        {
            object navigation = typeof(KeyboardNavigation).GetProperty("Current", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null, null);
            return (Adorner)typeof(KeyboardNavigation).GetField("_focusVisualAdornerCache", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(navigation);
        }

        /// <summary>How much of a ring is outside of what can be seen there. Empty: nothing.</summary>
        static string CutOff(Adorner ring)
        {
            string cut = "";
            foreach (FocusRing r in All<FocusRing>(ring))
                for (Visual v = ring; v != null && !(v is Window); v = VisualTreeHelper.GetParent(v) as Visual)
                {
                    Geometry clip = VisualTreeHelper.GetClip(v);
                    if (clip == null) continue;
                    Rect there = r.TransformToAncestor(v).TransformBounds(new Rect(r.RenderSize)), room = clip.Bounds;
                    double most = Math.Max(Math.Max(room.Left - there.Left, room.Top - there.Top), Math.Max(there.Right - room.Right, there.Bottom - room.Bottom));
                    if (most > 0.6) cut += most.ToString("0.#") + " kesik (" + v.GetType().Name + ") ";
                }
            return cut;
        }
    }
}
