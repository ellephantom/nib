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
- INSTALL.md: step-by-step install and 7-day refresh with Sideloadly and a free Apple ID.

### Build
- The iPad app is built automatically on GitHub (public repo, so the builds are free) whenever its code changes, producing `Nib.ipa`.
