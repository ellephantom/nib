# Installing Nib on the iPad (free Apple ID, no Mac)

Nib is installed with **Sideloadly** on Windows and signed with your own free Apple ID. A free-account app stops opening after **7 days**; re-installing (or Sideloadly's auto refresh) resets the clock. Settings are kept when you re-install.

## One-time PC setup

1. **Swap to the website versions of iTunes and iCloud.** Sideloadly does not work with the Microsoft Store versions.
   - Settings → Apps → Installed apps: uninstall **iTunes**, **iCloud** and **Apple Devices** (the Microsoft Store ones).
   - Install the website versions (both download straight from Apple):
     - iTunes 64-bit: https://www.apple.com/itunes/download/win64
     - iCloud: https://updates.cdn-apple.com/2020/windows/001-39935-20200911-1A70AA56-F448-11EA-8CC0-99D41950005E/iCloudSetup.exe (an older 2020 build, the one Sideloadly links to)
   - Install one at a time (iTunes first), then restart the PC.
   - You don't need to sign in to this iCloud: Sideloadly only uses the parts it installs. This old version can't sign in anymore ("error connecting to the Apple ID server"), so iCloud Drive/Photos sync on the PC is off while it's installed.
   - The website iTunes brings its own Apple Mobile Device Service, which Nib's USB link also uses.
2. **Install Sideloadly** from https://sideloadly.io.

## Install or update Nib

1. Get the newest `Nib.ipa`. Claude leaves it in `D:\Projects\Nib\dist\Nib.ipa`. It's also on GitHub: repo → Actions → newest "iPad build" → artifact **Nib-ipa** (unzip it).
2. Plug the iPad into the PC with USB-C and unlock it. If it asks, tap **Trust This Computer** and enter the iPad passcode.
3. Open Sideloadly. Pick the iPad at the top, drag `Nib.ipa` onto the window, and type your Apple ID email.
   - Optional: **Advanced options → Auto refresh** lets the Sideloadly daemon renew Nib before it expires whenever the iPad is seen over USB or Wi-Fi (the PC has to be on).
4. Click **Start**. Enter your Apple ID password and the two-factor code when Sideloadly asks for them.
5. **First install only, on the iPad:**
   - Settings → General → VPN & Device Management → tap your Apple ID under Developer App → **Trust**.
   - Settings → Privacy & Security → **Developer Mode** → on. The iPad restarts; confirm **Turn On** afterwards. (This switch appears only after the first sideload.)

## What to check in Nib (step 2 test)

Open Nib in landscape. The screen is black with a small grey readout in the top-left corner:

- **link: waiting for PC.** Correct for now; the PC side comes in step 3.
- Hold the Pencil just above the screen: **pencil: hovering**, a hollow ring follows it, and **hover height** changes as you lift.
- Draw: **touching**, the dot grows with **pressure**, and **samples/s** should be about **240** while you move.
- Tilt the Pencil: **altitude** (90° = upright) and **azimuth** change. Roll it in your fingers: **barrel roll** changes.
- **Squeeze** and **double-tap**: their counters go up and the Pencil gives a small buzz.
- Fingers and your palm do nothing. A **three-finger tap** hides or shows the readout.

## Refreshing every 7 days

Re-do "Install or update Nib" with the same Apple ID (no need to delete the old one), or turn on Auto refresh.

Free Apple ID limits: at most 3 sideloaded apps at once, and 10 new app IDs per 7 days (re-installing Nib doesn't use a new one).

## Installing Nib on the PC

Nib for Windows lives in `D:\Tools\Nib`, with a Start menu shortcut. To install it, or to update it after a change:

1. Quit Nib if it's running (right-click the tray icon → **Quit Nib**).
2. In PowerShell, run `D:\Projects\Nib\tool\install.ps1`.
3. Start **Nib** from the Start menu. It sits in the tray (bottom right, by the clock); it doesn't start with Windows.

Double-click the tray icon for **Settings**: which monitor (or part of one) the iPad draws on, the pressure curve, and what squeeze and double-tap do. **Ctrl+Alt+M** switches monitors from anywhere. Your settings are kept in `%APPDATA%\Nib\settings.json`.

### Start Nib when the iPad is plugged in (optional)

- **PC:** run `D:\Projects\Nib\tool\start-with-ipad.ps1` once. Windows then starts Nib whenever the iPad connects (it watches for the "Apple iPad" connection entry in Windows' device log). Nothing runs before that, and Nib doesn't start at sign-in. To undo it, run `D:\Projects\Nib\tool\start-with-ipad.ps1 -Remove`.
- **iPad:** in the **Shortcuts** app, go to **Automation** → **+** → **Charger** → **Is Connected** → **Run Immediately** (turn off **Notify When Run**) → **Next** → **New Blank Automation** → **Add Action** → **Open App** → **Nib** → **Done**. Nib then opens whenever a charger or the PC is plugged in. If the iPad is locked, it appears once you unlock it.
