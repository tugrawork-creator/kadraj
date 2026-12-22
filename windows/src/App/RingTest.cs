using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Kadraj.Design;
using Kadraj.Editor;

namespace Kadraj.App
{
    static partial class UiTest
    {
        /// <summary>Somebody uses nothing but the keys for a while. After that everything is as before, and the window knows that they are done.</summary>
        static void WithKeys(Action action)
        {
            InputDevice device = InputManager.Current.MostRecentInputDevice;
            IInputElement before = Keyboard.FocusedElement;
            Use(Keyboard.PrimaryDevice);
            action();
            Use(device);
            Keyboard.ClearFocus();
            if (before != null) before.Focus();
        }

        /// <summary>
        /// Goes through a window, or a part of it, with the Tab key: whatever has the keyboard has its ring, and nothing cuts that off.
        /// Things of which one is chosen are one stop, at that one.
        /// </summary>
        static void RingsAreWhole(Window w, FrameworkElement part, string where)
        {
            WithKeys(() => WalkThrough(w, part, where));
        }

        static void WalkThrough(Window w, FrameworkElement part, string where)
        {
            int stops = 0, rings = 0;
            string wrong = "";
            HashSet<DependencyObject> seen = new HashSet<DependencyObject>(), sets = new HashSet<DependencyObject>();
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
                Panel set = now is Tile || now is RadioButton ? VisualTreeHelper.GetParent(now) as Panel : null;
                if (set != null && !sets.Add(set)) wrong += "\n         \"" + TextOf(now) + "\": aynı takımda ikinci durak";
                else if (set != null && !IsChosen(now) && set.Children.OfType<UIElement>().Any(IsChosen)) wrong += "\n         \"" + TextOf(now) + "\": seçili olan değil";
                now.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            Check(rings > 0 && wrong == "", where + ": sekme tuşuyla " + stops + " durak, " + rings + " halkanın hiçbiri kesik değil" + wrong);
        }

        static bool IsChosen(UIElement one)
        {
            return one is Tile ? ((Tile)one).IsChosen : one is RadioButton && ((RadioButton)one).IsChecked == true;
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
