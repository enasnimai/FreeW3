# Contributing to FreeW3

Thanks for helping. FreeW3 is a hobby project, so an answer may take a few days.

## Ideas and bugs
Open an [issue](../../issues/new/choose). One subject per issue is easiest to follow. Report a vulnerability in private: see [SECURITY.md](SECURITY.md).

## Code
1. For anything larger than a small fix, open an issue first. That avoids double work.
2. Make a fork and a branch, and keep the change small.
3. Build and test on Windows with the .NET 10 SDK:

   ```powershell
   dotnet build .\TransparentBrowser\TransparentBrowser.csproj -c Release
   dotnet run --project .\TransparentBrowser.Tests\TransparentBrowser.Tests.csproj -c Release
   ```
4. Open a pull request to `main`. Say what changes for the user and how you tested it. The unit tests run by themselves after a maintainer approves the first run.

## Rules of the project
- The program, its help and its documentation are in English. Comments in the code are in Dutch; comments in English are fine too.
- **Nothing readable on disk.** With the lock on, everything FreeW3 stores is encrypted, temporary files included.
- **The VPN never falls back** to the normal connection without the user knowing.
- **FreeW3 never runs a downloaded program or script by itself.**
- No visited addresses, names or other personal data in logs.
- AI may suggest, but never acts or blocks by itself.
- Components stay in the folder of FreeW3. Nothing extra is installed in Windows.
- A new library needs a license that fits GPL-3.0, a line in `THIRD-PARTY-LICENSES.txt`, and a line in `vendor-versions.json` if its files are in this repository.

You may use AI tools. Check the result yourself, and only send what you understand.

Your contribution is published under the [GPL-3.0](LICENSE). For the name and the logo, see [TRADEMARK.md](TRADEMARK.md).
