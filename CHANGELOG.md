# Changelog

All notable changes to Nib (iPad + Apple Pencil Pro as a wired pen tablet for Windows) are listed here.

## [Unreleased]

### Added
- PC pen test (`Nib.PenTest`): Windows now sees a fake pen from Nib that sends pressure, tilt, barrel rotation and hover, the same as a real pen tablet.
- `self-test`: opens a small test window, draws into it by itself, and checks that every pen value arrives exactly. It checks both the Windows Ink side (the one Photoshop reads) and the Chromium side (the one Moko reads), then saves a screenshot.
- `stroke`: draws a five-row test card at the mouse pointer, so you can check pressure, tilt and rotation in Photoshop or Moko yourself.
- iPad app: a full-screen black surface that reads the Apple Pencil Pro at its full sample rate, including pressure, tilt, barrel roll, hover height, squeeze and double-tap. Squeeze and double-tap give a small haptic buzz. Fingers and your palm are ignored.
- iPad debug readout showing the live Pencil values, samples per second and link status; a three-finger tap hides or shows it.
- iPad app waits for the PC over USB (the PC side comes next).
- Nib tray app for Windows: finds the iPad over USB through Apple's own service and connects to the Nib app on it. It reconnects by itself after unplugging, after closing and reopening Nib, or when the iPad sleeps. The tray icon is grey when there's no iPad, amber when it's waiting for the Nib app, and blue when connected.
- Live view window (double-click the tray icon): link status, samples per second, USB round-trip time, pen latency, the live Pencil values, squeeze/double-tap counts, and a preview of what you draw on the iPad.
- INSTALL.md: step-by-step install and 7-day refresh with Sideloadly and a free Apple ID.
- Drawing on the iPad now moves a real Windows pen on your main monitor, with pressure, tilt, barrel rotation and hover, so it works in Photoshop, Moko and any other pen app. Each sample is passed to Windows the moment it arrives.
- The iPad is mapped to the screen with the proportions kept: it uses a full-width band of the iPad with the screen's shape, so circles stay round and every corner of the screen is reachable. The iPad dims the area outside that band and outlines it.
- "Pen input" switch in the tray menu, to turn the pen off without unplugging (it's on by default).
- The live view shows whether pen input is on, the screen size it's mapped to, and the mapped band on the iPad preview.
- Squeeze the Pencil to switch between brush and eraser: Nib presses E or B for you in Photoshop or Moko.
- Double-tap the Pencil for a one-shot eyedropper: Nib holds Alt, your next tap picks the colour, and lifting the Pencil lets go of Alt. Double-tap again to cancel; it also cancels by itself after 6 seconds. Letting go of Alt never pops open the app's menu bar.
- The live view shows the current tool (brush, eraser or eyedropper) and the last shortcut sent.
- If the iPad never reports that the Pencil has left (for example, if the cable is pulled mid-stroke), Nib lifts the Windows pen by itself after half a second.

### Changed
- The iPad app (now version 0.2.0) sends all the Pencil samples of each screen refresh in one go, and stops sending hover messages while the tip is touching, so a stroke can't break when the tip lands.

### Fixed
- Twisting the Pencil turned rotation brushes the wrong way; they now turn the same way as the Pencil.
- The degree sign next to the tilt and roll values showed as "Â°" in the live view and on the iPad readout.

### Build
- The iPad app is built automatically on GitHub (public repo, so the builds are free) whenever its code changes, producing `Nib.ipa`.
