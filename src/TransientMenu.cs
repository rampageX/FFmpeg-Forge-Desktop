using System;
using System.Windows.Forms;

namespace FFmpegForge
{
    // Closed is raised inside ToolStripDropDown.SetVisibleCore. Disposing there
    // invalidates the handle before WinForms finishes reparenting and menu mode.
    internal static class TransientMenu
    {
        internal static void DisposeAfterClose(Control owner, ContextMenuStrip menu)
        {
            menu.Closed += delegate
            {
                // Post to an existing UI handle, never dispose inside Closed.
                Control target = owner.IsHandleCreated && !owner.IsDisposed ? owner : menu;
                if (!target.IsHandleCreated || target.IsDisposed) return;
                target.BeginInvoke((MethodInvoker)delegate
                {
                    if (!menu.IsDisposed) menu.Dispose();
                });
            };
        }
    }
}
