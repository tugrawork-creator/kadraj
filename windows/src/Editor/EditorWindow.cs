using System.Windows;
using Kadraj.Design;
using Kadraj.Models;

namespace Kadraj.Editor
{
    /// <summary>The window for one recording.</summary>
    sealed class EditorWindow : KadrajWindow
    {
        public EditorWindow(Project p) : base(p.Name, ResizeMode.CanResize, 0.5)
        {
        }

        public void SaveNow()
        {
        }
    }
}
