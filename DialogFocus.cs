using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace SplashAddon
{
    /// <summary>
    /// Keeps the menus and the on-screen keyboard of Playnite's Fullscreen mode usable. When Playnite comes to the front,
    /// for example a second after a game has closed, it activates its main window even while a menu is open on top of it.
    /// The main window is blocked at that time, so the controller then reaches neither of the two.
    /// </summary>
    internal static class DialogFocus
    {
        /// <summary>The menu or other dialog that blocks Playnite's main window, or null.</summary>
        public static Window FindOpenDialog(Window mainWindow, Window splashWindow)
        {
            if (mainWindow == null || IsEnabled(mainWindow))
            {
                return null;
            }

            // With several dialogs on top of each other, only the last one is not blocked.
            return Application.Current.Windows.Cast<Window>()
                .LastOrDefault(w => w != mainWindow && w != splashWindow && w.IsVisible && IsEnabled(w));
        }

        public static bool HasFocus(Window dialog)
        {
            var focused = Keyboard.FocusedElement as DependencyObject;
            if (!dialog.IsActive || focused == null)
            {
                return false;
            }

            // An open drop-down list may not belong to any window, which is fine.
            var window = Window.GetWindow(focused);
            return window == null || window == dialog;
        }

        public static void Focus(Window dialog)
        {
            dialog.Activate();

            // The button that was selected before, or else the first one.
            var last = FocusManager.GetFocusedElement(dialog);
            if (last == null || last == dialog || Keyboard.Focus(last) != last)
            {
                dialog.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }

        private static bool IsEnabled(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            return handle != System.IntPtr.Zero && NativeMethods.IsWindowEnabled(handle);
        }
    }
}
