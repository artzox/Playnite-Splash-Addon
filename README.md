# Splash Addon for Playnite

Shows a full-screen splash screen when you start a game, using the game's background and logo. It covers the desktop, launchers and black screens while the game loads, then brings the game to the front and fades out.

It can also switch between the game and Playnite with the PS / Guide button, and lets you type with the touchpad of a PlayStation controller.

Works in Desktop and Fullscreen mode. Touchpad typing is for Fullscreen mode.

## Features

### Splash screen

- **Your own artwork.** The splash uses the background from your Playnite library, and the game's logo if you have one.
- **Switches to the game by itself.** When the game's window appears, it gets focus behind the splash, so you don't end up back in Playnite when the splash closes.
- **Waits for slow games.** The splash can stay up past its duration until the game's window appears.
- **Flexible timing.** Set one duration for everything, or different ones per platform and per game.
- **Delay for black screens and intros.** Keep the splash up for a set number of seconds after the game appears.
- **Per-game settings** in the right-click menu.
- **Splash when a game closes** (optional), to cover the way back to Playnite.
- **Close it early** with Circle / B on a controller, Esc or a mouse click. This only hides the splash. The game keeps starting.

### Controller

- **[Switch with the PS / Guide button](#switching-with-the-ps--guide-button)** (optional). One press goes from the game to Playnite, another one goes back. It also works in games that use a DualSense directly, and a keyboard key can do the same.
- **Pause the game while Playnite is in front** (optional), for games that still react to the controller in the background.
- **No double input with DS4Windows.** With PS / Guide button switching on, Playnite uses either the PlayStation controller or its virtual copy, never both.
- **[Type with the touchpad](#typing-with-the-touchpad)** (optional). Each finger on the touchpad of a DualSense or DualShock 4 gets a cursor on the on-screen keyboard. You can also point at the letters with the motion sensor.
- **[Keeps the ScreenSaver add-on away](#controllers)** while you use a PlayStation controller in Playnite.
- **Check controllers** in the settings shows which controllers the add-on can read.

## Installation

1. Download the latest `.pext` file from [Releases](https://github.com/artzox/Playnite-Splash-Addon/releases/latest).
2. Open it with Playnite and confirm the installation.
3. Restart Playnite.

To show logos, also install the **Extra Metadata Loader** add-on and download logos for your games. Without a logo, the splash shows only the background.

If you use another splash screen add-on, turn it off so that two don't appear at once.

## Settings

Open the add-on settings in Playnite and select **Splash Addon**.

| Setting | Default | What it does |
|---|---|---|
| Default Splash Screen Duration | 10 s | How long the splash shows when no platform or game duration applies. |
| Splash Screen Logo Size | 300 px | Width of the logo. The height follows. |
| Wait for game to start before timing | Off | Keeps the splash up until Playnite reports that the game has started. The time already spent counts towards the duration. |
| Switch to the game automatically | On | Gives the game focus when its window appears. |
| Close the splash screen as soon as the game is ready | Off | Closes the splash before its duration ends if the game is ready sooner. |
| Keep the splash screen up until the game is ready | On | Waits past the duration if the game is slow to appear. |
| Longest extra wait | 60 s | Limit for the setting above. |
| Delay after the game appears | 0 s | Extra time to cover black screens and intros. You choose the time. The add-on can't detect when an intro ends. |
| Programs that are never the game | Empty | Launchers to ignore, one per line, such as `launcher.exe`. |
| Games to leave alone | Empty | Games that are not switched to automatically. |
| Show the splash screen again when a game closes | Off | Shows the splash for a few seconds after you quit a game. Skipped when another game is starting or running, and after sessions shorter than 15 seconds. |
| Switch between the game and Playnite with the PS / Guide button | Off | See [below](#switching-with-the-ps--guide-button). |
| Use a PlayStation controller in Playnite only while it has no virtual copy | On | For DS4Windows. Prevents double input, and keeps the controller working in Playnite when a game uses it directly or Playnite misses that it was reconnected. Only active together with the setting above. |
| Pause the game while Playnite is in front | Off | For games that still react to the controller in the background. Works after switching with the PS / Guide button. Not for online games. A game that minimizes itself is not paused. |
| Keyboard key that does the same | Empty | A key such as `Pause` that counts as the PS / Guide button. |
| Type on the on-screen keyboard with the touchpad and motion sensor | Off | See [below](#typing-with-the-touchpad). |
| Use platform-specific timers | Off | Sets a duration for up to 10 platforms. |
| Game-Specific Durations | Empty | One `DatabaseID:Seconds` per line. |
| Excluded Game IDs | Empty | Games that never show the splash. |

A game's own duration comes first, then its platform's, then the default.

### Settings for one game

Right-click a game, or several at once, and open **Splash Addon** to:

- turn the splash screen off or on
- turn automatic switching off or on
- set the duration
- set the delay after the game appears

## Switching with the PS / Guide button

Turn on *Switch between the game and Playnite with the PS / Guide button* in the settings. It works from the next game you start, in Desktop and Fullscreen mode. A short press goes to Playnite, another one back to the game. A press during the splash screen goes to Playnite. Long presses and presses together with another button are ignored.

The button is read from Xbox-style controllers, from DualSense and DualShock 4 controllers over USB and Bluetooth, and from the virtual controllers DS4Windows creates.

**Check controllers** in the settings shows which controllers can be read. If a DualSense is listed as hidden, add `Playnite.FullscreenApp.exe` and `Playnite.DesktopApp.exe` to the applications list in HidHide. If that isn't possible, let DS4Windows press a keyboard key with the PS button, and enter that key in the settings.

Other programs react to the same button. If they get in the way, turn off the Guide button in Steam (Settings > Controller) and in Xbox Game Bar (Windows Settings > Gaming). Playnite's own *Guide button focuses Playnite* is not needed any more.

## Typing with the touchpad

Turn on *Type on the on-screen keyboard with the touchpad and motion sensor* in the settings. It works with DualSense and DualShock 4 controllers on the on-screen keyboard of Fullscreen mode, in any theme.

- **Touchpad:** the touchpad stands for the whole keyboard. Put one or two fingers on it, and each gets a cursor. Press the touchpad to type the letter under the finger you moved last. Cross types the highlighted letter too.
- **Motion sensor:** press L3 and turn the controller to move a single cursor. Press the touchpad or Cross to type. L3, the D-pad or the left stick turns it off.

The controller itself has to be readable, which **Check controllers** in the settings shows. If it is hidden by HidHide, see [above](#switching-with-the-ps--guide-button). Over Bluetooth, a controller only sends its touchpad once a program such as DS4Windows has asked for it.

While a finger is on the touchpad, the keyboard ignores the mouse, because DS4Windows can use the touchpad as one.

## Controllers

Circle / B is read from Xbox-style (XInput) controllers, and from any controller through Playnite while Playnite reports its buttons. A PlayStation controller also works through a tool such as DS4Windows. If that tool switches the controller to native DualSense mode for a game, the button may stop closing the splash, but the splash still closes by itself.

The add-on only reads the controller, so Playnite and the game receive the same button press.

The [ScreenSaver](https://github.com/cnapolit/ScreenSaver) add-on doesn't notice a PlayStation controller by itself. Splash Addon tells it when one is used, so the screen saver stays off while you navigate or type. Outside the on-screen keyboard, stick movement only counts while *Switch between the game and Playnite with the PS / Guide button* and *Use a PlayStation controller in Playnite only while it has no virtual copy* are on. Buttons always count.

## Troubleshooting

- **The wrong window comes to the front.** Add that program under *Programs that are never the game*, or turn automatic switching off for that game.
- **The splash closes while the screen is still black.** Set a delay after the game appears for that game.
- **The splash covers a login or update window.** Close it with Circle / B, Esc or a click.
- **The PS / Guide button does nothing.** Use *Check controllers* in the settings. Games that run as administrator can block the switch unless Playnite also runs as administrator.
- **The game doesn't come to the front.** Open an [issue](https://github.com/artzox/Playnite-Splash-Addon/issues) and attach `extensions.log` from Playnite's data folder. Check it for personal details first.

## Requirements

Playnite 10 with SDK 6.12 or newer.

## Contributions

Splash Addon is made by [Artzox](https://github.com/artzox). Several features in 1.2.0 are based on ideas from forks of this add-on. Thank you to their authors:

| Feature | Idea from |
|---|---|
| Per-game settings in the right-click menu | [Ad1Bb](https://github.com/Ad1Bb), [Splash Plus](https://github.com/Ad1Bb/Splash-Plus) |
| Delay after the game appears | [Ad1Bb](https://github.com/Ad1Bb), [Splash Plus](https://github.com/Ad1Bb/Splash-Plus) |
| List of programs that are never the game | [Ad1Bb](https://github.com/Ad1Bb), [Splash Plus](https://github.com/Ad1Bb/Splash-Plus) |
| Reading Circle / B directly from the controller, and closing with Esc or a click | [Ad1Bb](https://github.com/Ad1Bb), [Splash Plus](https://github.com/Ad1Bb/Splash-Plus) |
| Loading large artwork in the background | [Ad1Bb](https://github.com/Ad1Bb), [Splash Plus](https://github.com/Ad1Bb/Splash-Plus) |
| Splash screen when a game closes | [EvoShot](https://github.com/EvoShot), [VibeSplash](https://github.com/EvoShot/Playnite-Splash-Addon-VibeSplash) |

These features were written anew for Splash Addon rather than copied from the forks.
