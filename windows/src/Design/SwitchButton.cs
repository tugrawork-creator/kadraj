using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;

namespace Kadraj.Design
{
    /// <summary>
    /// A switch that does the same for Narrator as for the mouse. WPF's own only changes how it looks when it is switched
    /// through the accessibility interface, without a click that anybody would hear of.
    /// </summary>
    sealed class SwitchButton : ToggleButton
    {
        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new Peer(this);
        }

        sealed class Peer : ToggleButtonAutomationPeer, IToggleProvider
        {
            public Peer(SwitchButton owner) : base(owner) { }

            void IToggleProvider.Toggle()
            {
                if (!IsEnabled()) throw new ElementNotEnabledException();
                ((SwitchButton)Owner).OnClick();
            }

            ToggleState IToggleProvider.ToggleState
            {
                get { return ((SwitchButton)Owner).IsChecked == true ? ToggleState.On : ToggleState.Off; }
            }
        }
    }
}
