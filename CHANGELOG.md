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

### Fixed
- The degree sign next to the tilt and roll values showed as "Â°" in the live view and on the iPad readout.

### Build
- The iPad app is built automatically on GitHub (public repo, so the builds are free) whenever its code changes, producing `Nib.ipa`.
