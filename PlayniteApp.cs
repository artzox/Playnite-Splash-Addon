using System;
using System.Reflection;

namespace SplashAddon
{
    /// <summary>
    /// Playnite's own application object, for things the SDK does not offer. It is not the same as
    /// <see cref="System.Windows.Application.Current"/>, which only holds the windows.
    /// </summary>
    internal static class PlayniteApp
    {
        /// <exception cref="MissingMemberException">This version of Playnite is built differently.</exception>
        public static object Current
        {
            get
            {
                var type = Type.GetType("Playnite.PlayniteApplication, Playnite");
                var property = type?.GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
                return property?.GetValue(null) ?? throw new MissingMemberException("Playnite's application object was not found");
            }
        }
    }
}
