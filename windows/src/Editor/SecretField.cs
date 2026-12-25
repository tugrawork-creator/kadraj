using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Kadraj.Design;

namespace Kadraj.Editor
{
    /// <summary>A field for something that nobody has to see.</summary>
    sealed class SecretField : Grid
    {
        readonly PasswordBox box = new PasswordBox { MaxLength = 400 };

        public event Action Entered;

        /// <param name="isLarge">With a lock in it, for a field that stands by itself</param>
        public SecretField(string name, string placeholder, bool isLarge = false)
        {
            TextBlock hint = Ui.Text(placeholder, 14, null, Theme.Text3);
            hint.Margin = new Thickness(isLarge ? 43 : 14, 0, 10, 0);
            hint.IsHitTestVisible = false;
            if (isLarge)
            {
                box.Height = 44;
                box.Padding = new Thickness(40, 0, 11, 0);
            }
            AutomationProperties.SetName(box, name);
            box.PasswordChanged += delegate { hint.Visibility = box.Password.Length == 0 ? Visibility.Visible : Visibility.Hidden; };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (Entered != null) Entered();
            };
            Children.Add(box);
            Children.Add(hint);
            if (!isLarge) return;
            TextBlock sign = Ui.Margin(Ui.Icon(Glyph.Lock, 16, Theme.Text2), 15, 0, 0, 0);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            sign.IsHitTestVisible = false;
            Children.Add(sign);
        }

        public string Value
        {
            get { return box.Password; }
            set { box.Password = value; }
        }

        /// <summary>The grid itself cannot have it.</summary>
        public new bool Focus()
        {
            return box.Focus();
        }
    }
}
