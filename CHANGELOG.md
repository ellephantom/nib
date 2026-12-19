# Changelog

All notable changes to Nib (iPad + Apple Pencil Pro as a wired pen tablet for Windows) are listed here.

## [Unreleased]

### Added
- PC pen test (`Nib.PenTest`): Windows now sees a fake pen from Nib that sends pressure, tilt, barrel rotation and hover, the same as a real pen tablet.
- `self-test`: opens a small test window, draws into it by itself, and checks that every pen value arrives exactly. It checks both the Windows Ink side (the one Photoshop reads) and the Chromium side (the one Moko reads), then saves a screenshot.
- `stroke`: draws a five-row test card at the mouse pointer, so you can check pressure, tilt and rotation in Photoshop or Moko yourself.
