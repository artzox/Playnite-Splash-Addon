# Splash Addon for Playnite

Shows a full-screen splash screen when you start a game, using the game's background and logo. It covers the desktop, launchers and black screens while the game loads, then brings the game to the front and fades out.

Works in Desktop and Fullscreen mode.

## Features

- **Your own artwork.** The splash uses the background from your Playnite library, and the game's logo if you have one.
- **Switches to the game by itself.** When the game's window appears, it gets focus behind the splash, so you don't end up back in Playnite when the splash closes.
- **Waits for slow games.** The splash can stay up past its duration until the game's window appears.
- **Flexible timing.** Set one duration for everything, or different ones per platform and per game.
- **Delay for black screens and intros.** Keep the splash up for a set number of seconds after the game appears.
- **Per-game settings** in the right-click menu.
- **Splash when a game closes** (optional), to cover the way back to Playnite.
- **Close it early** with Circle / B on a controller, Esc or a mouse click. This only hides the splash. The game keeps starting.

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

## Controllers

Circle / B is read from Xbox-style (XInput) controllers, and from any controller through Playnite while Playnite reports its buttons. A PlayStation controller also works through a tool such as DS4Windows. If that tool switches the controller to native DualSense mode for a game, the button may stop closing the splash, but the splash still closes by itself.

The add-on only reads the controller, so Playnite and the game receive the same button press.

## Troubleshooting

- **The wrong window comes to the front.** Add that program under *Programs that are never the game*, or turn automatic switching off for that game.
- **The splash closes while the screen is still black.** Set a delay after the game appears for that game.
- **The splash covers a login or update window.** Close it with Circle / B, Esc or a click.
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
