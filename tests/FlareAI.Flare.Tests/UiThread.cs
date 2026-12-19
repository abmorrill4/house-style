using System.Threading;
using System.Windows.Forms;

namespace FlareAI.Flare.Tests
{
    /// <summary>What every UI test's STA thread does first.</summary>
    internal static class UiThread
    {
        /// <summary>
        /// Gives the thread a Windows Forms context that stays. Windows Forms installs one itself with the first control,
        /// and takes it away again when a message loop ends, Application.DoEvents included. After that a
        /// BackgroundWorker finishes on a pool thread and touches the dialog from there, which is what hung
        /// Setup_FeedbackStatus_ChecksAWritableAndAnUnwritableFolder on the hosted runner (#295). In Flare the UI thread
        /// keeps its context, so this is how the dialogs really run.
        /// </summary>
        public static void Enter()
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        }
    }
}
