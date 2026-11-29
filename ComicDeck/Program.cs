using System;
using System.Collections.Generic;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Windows.AppLifecycle;

namespace ComicDeck
{
    public static class Program
    {
        private const string InstanceKey = "ComicDeck-main";

        [STAThread]
        private static int Main()
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            var args = AppInstance.GetCurrent().GetActivatedEventArgs();
            var main = AppInstance.FindOrRegisterForKey(InstanceKey);

            if (!main.IsCurrent)
            {
                Redirect(main, args);   // another window exists: hand over and exit
                return 0;
            }

            // Later launches are redirected to this event, on a background thread.
            main.Activated += (_, e) => App.OnRedirectedActivation(e);

            Microsoft.UI.Xaml.Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });

            return 0;
        }

        /// <summary>
        /// Redirects from a background task and waits with a COM-aware wait, because blocking an
        /// STA thread on the redirect call can deadlock.
        /// </summary>
        private static void Redirect(AppInstance target, AppActivationArguments args)
        {
            AllowSetForegroundWindow((int)target.ProcessId);   // lets the running instance take focus

            var done = CreateEventW(IntPtr.Zero, true, false, null);
            Task.Run(() =>
            {
                try { target.RedirectActivationToAsync(args).AsTask().Wait(); }
                finally { SetEvent(done); }
            });

            _ = CoWaitForMultipleObjects(0, 0xFFFFFFFF, 1, [done], out _);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEventW(IntPtr attributes, bool manualReset, bool initialState, string? name);

        [DllImport("kernel32.dll")]
        private static extern bool SetEvent(IntPtr handle);

        [DllImport("ole32.dll")]
        private static extern uint CoWaitForMultipleObjects(uint flags, uint timeout, uint count, IntPtr[] handles, out uint index);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);
    }
}
