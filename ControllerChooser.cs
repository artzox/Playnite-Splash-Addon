using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace SplashAddon
{
    /// <summary>
    /// Keeps one real PlayStation controller from working twice in Playnite. DS4Windows turns it into a virtual
    /// controller, but only in some profiles: while the virtual one exists, Playnite ignores the real one, and as soon
    /// as it is gone, Playnite listens to the real one again.
    /// </summary>
    internal static class ControllerChooser
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // The DualShock 4 that DS4Windows can create has a revision in its path, a real one has not.
        private static readonly Regex VirtualSony = new Regex(@"vid_054c&pid_05c4&rev_", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Turns Playnite's controllers on or off. Returns one line for each change.</summary>
        public static List<string> Apply()
        {
            var playnite = PlayniteApp.Current;
            var changes = new List<string>();
            var manager = playnite.GetType().GetProperty("GameController", Members)?.GetValue(playnite);
            var controllers = (manager?.GetType().GetField("Controllers", Members)?.GetValue(manager) as IEnumerable)?.Cast<object>().ToList();
            if (controllers == null)
            {
                return changes;
            }

            var paths = controllers.Select(c => c.GetType().GetProperty("Path", Members)?.GetValue(c) as string ?? string.Empty).ToList();
            var hasVirtual = paths.Any(IsVirtual);
            for (var i = 0; i < controllers.Count; i++)
            {
                if (IsVirtual(paths[i]) || !SonyHidReader.IsSony(paths[i]))
                {
                    continue;
                }

                var enabled = EnabledProperty(controllers[i]);
                if (enabled == null || (bool)enabled.GetValue(controllers[i]) == !hasVirtual)
                {
                    continue;
                }

                enabled.SetValue(controllers[i], !hasVirtual);
                changes.Add(hasVirtual
                    ? "Playnite ignores the PlayStation controller while its virtual copy is connected"
                    : "Playnite listens to the PlayStation controller, no virtual copy is connected");
            }

            return changes;
        }

        /// <summary>
        /// Playnite 10.51 has two properties of this name, and only the one of the most derived class counts.
        /// Newer versions have just the one of the base class.
        /// </summary>
        public static PropertyInfo EnabledProperty(object controller)
        {
            for (var type = controller.GetType(); type != null; type = type.BaseType)
            {
                var property = type.GetProperty("Enabled", Members | BindingFlags.DeclaredOnly);
                if (property != null)
                {
                    return property;
                }
            }

            return null;
        }

        private static bool IsVirtual(string path)
        {
            return path.StartsWith("XInput#", StringComparison.OrdinalIgnoreCase) || VirtualSony.IsMatch(path);
        }
    }
}
