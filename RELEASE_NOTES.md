# v0.1.1

Bug fix release.

## Fixes

- Fixed automatic Codex discovery after Codex Store package updates.
- Added `Get-AppxPackage OpenAI.Codex` based discovery.
- Added fallback scanning for multiple `OpenAI.Codex_*` package versions under `WindowsApps`.

## Tested

- Windows 11
- Codex desktop 26.609.4994.0

# v0.1.0

First public release.

## Features

- Creates a patched local clone of Codex desktop instead of modifying the protected Store installation in place.
- Supports configurable history limits from 51 to 999.
- Dynamically detects the current Codex history limit before patching.
- Updates both request and display slice limits.
- Updates ASAR integrity metadata for the patched chunk.
- Writes normal logs by default.
- Supports `--beta-log` for internal detailed patch diagnostics.

## Tested

- Windows 11
- Codex desktop 26.608.1337.0

## Notes

This release is framework-dependent and requires .NET 9 Runtime or SDK.