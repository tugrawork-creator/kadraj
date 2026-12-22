using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kadraj.Design
{
    /// <summary>
    /// A list that opens. Whoever has chosen something in it with the mouse goes on with the window: a closed list that keeps
    /// the focus takes the next letter, or a turn of the wheel, for another choice.
    /// </summary>
    sealed class Picker : ComboBox
    {
        /// <summary>How an inline one shows what is chosen while it is closed. The open list may say more about it.</summary>
        public DataTemplate Closed { get; set; }

        /// <param name="isInline">In a line of text: only the name of what is chosen, and a small arrow</param>
        public Picker(bool isInline = false)
        {
            Closed = (DataTemplate)Theme.Styles["Trimmed"];
            Style = isInline ? Theme.Style("InlinePicker") : (Style)Theme.Styles[typeof(ComboBox)];
            if (isInline) ItemTemplate = (DataTemplate)Theme.Styles["Trimmed"];
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            Window window = Window.GetWindow(this);
            if (window == null || !IsKeyboardFocusWithin || InputManager.Current.MostRecentInputDevice is KeyboardDevice) return;
            // A window gives the focus back to whoever had it last, so it has to forget that first.
            FocusManager.SetFocusedElement(window, null);
            window.Focus();
        }

        /// <summary>A closed one leaves the wheel to the page that it is on.</summary>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (IsDropDownOpen) base.OnMouseWheel(e);
        }
    }
}
