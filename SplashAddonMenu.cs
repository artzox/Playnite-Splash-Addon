using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace SplashAddon
{
    /// <summary>Per-game settings in the right-click menu. They edit the same lists as the settings page.</summary>
    public partial class SplashAddonPlugin
    {
        private const string MenuName = "Splash Addon";

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            var ids = args.Games.Select(g => g.Id.ToString()).ToList();
            if (ids.Count == 0)
            {
                yield break;
            }

            var isExcluded = ids.All(id => Contains(_settings.ExcludedGameIds, id));
            yield return Item(isExcluded ? "Turn the splash screen on" : "Turn the splash screen off", () =>
                _settings.ExcludedGameIds = Toggle(_settings.ExcludedGameIds, ids, !isExcluded));

            var isLeftAlone = ids.All(id => Contains(_settings.NoAutoSwitchGameIds, id));
            yield return Item(isLeftAlone ? "Turn automatic switching on" : "Turn automatic switching off", () =>
                _settings.NoAutoSwitchGameIds = Toggle(_settings.NoAutoSwitchGameIds, ids, !isLeftAlone));

            yield return Item("Set the duration" + Current(_settings.GameSpecificDurations, ids), () =>
                AskSeconds("Splash screen duration in seconds:", _settings.GameSpecificDurations, ids, 1,
                    values => _settings.GameSpecificDurations = values));
            if (ids.Any(_settings.GameSpecificDurations.ContainsKey))
            {
                yield return Item("Use the normal duration", () =>
                    _settings.GameSpecificDurations = Without(_settings.GameSpecificDurations, ids));
            }

            yield return Item("Set the delay after the game appears" + Current(_settings.GameSpecificReadyDelays, ids), () =>
                AskSeconds("Seconds to keep the splash screen up after the game appears:", _settings.GameSpecificReadyDelays, ids, 0,
                    values => _settings.GameSpecificReadyDelays = values));
            if (ids.Any(_settings.GameSpecificReadyDelays.ContainsKey))
            {
                yield return Item("Use the normal delay", () =>
                    _settings.GameSpecificReadyDelays = Without(_settings.GameSpecificReadyDelays, ids));
            }
        }

        private GameMenuItem Item(string description, Action change)
        {
            return new GameMenuItem
            {
                MenuSection = MenuName,
                Description = description,
                Action = a =>
                {
                    change();
                    SavePluginSettings(_settings);
                }
            };
        }

        private void AskSeconds(string question, Dictionary<string, int> current, List<string> ids, int minimum, Action<Dictionary<string, int>> apply)
        {
            var known = current.TryGetValue(ids[0], out var seconds) ? seconds.ToString() : string.Empty;
            var answer = PlayniteApi.Dialogs.SelectString(question, MenuName, known);
            if (!answer.Result)
            {
                return;
            }

            if (!int.TryParse(answer.SelectedString?.Trim(), out var value) || value < minimum)
            {
                PlayniteApi.Dialogs.ShowErrorMessage($"Enter a whole number of seconds, {minimum} or more.", MenuName);
                return;
            }

            var values = new Dictionary<string, int>(current);
            ids.ForEach(id => values[id] = value);
            apply(values);
        }

        private static string Current(Dictionary<string, int> values, List<string> ids)
        {
            return ids.Count == 1 && values.TryGetValue(ids[0], out var seconds) ? $" (now {seconds} s)" : string.Empty;
        }

        private static bool Contains(List<string> list, string id)
        {
            return list.Any(a => a.Trim() == id);
        }

        private static List<string> Toggle(List<string> list, List<string> ids, bool add)
        {
            var others = list.Where(a => !ids.Contains(a.Trim()));
            return (add ? others.Concat(ids) : others).ToList();
        }

        private static Dictionary<string, int> Without(Dictionary<string, int> values, List<string> ids)
        {
            return values.Where(a => !ids.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value);
        }
    }
}
