# Third-Party Licenses and Tool Notices

This repository (**Life on Rails — Underrail Modular Mod Framework**) is licensed under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)).

Below are the licenses for third-party libraries redistributed with this project, as well as notices for external tools and software referenced or used during development (which are **not** bundled in this repository).

---

## 1. Bundled Libraries

### Harmony (`libs/0Harmony.dll` — `Lib.Harmony` v2.2.2)

- **Project:** https://github.com/pardeike/Harmony
- **License:** MIT License (also provided alongside the binary at `libs/0Harmony.LICENSE.txt`)
- **Copyright:** Copyright (c) 2017 Andreas Pardeike

```text
MIT License

Copyright (c) 2017 Andreas Pardeike

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Embedded Dependencies Inside `Lib.Harmony` v2.2.2 (`libs/0Harmony.dll`)

The .NET Framework 3.5/4.0 build of `0Harmony.dll` merges the following MIT-licensed libraries:

#### MonoMod (`MonoMod.Common`, `MonoMod.Utils`, `MonoMod.RuntimeDetour`)

- **Project:** https://github.com/MonoMod/MonoMod
- **License:** MIT License

```text
MIT License

Copyright (c) 2016-2022 MonoMod contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

#### Mono.Cecil

- **Project:** https://github.com/jbevain/cecil
- **License:** MIT License

```text
MIT License

Copyright (c) 2008 - 2015 Jb Evain
Copyright (c) 2008 - 2011 Novell, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 2. External Tools & Runtime Interoperability (Not Bundled)

The following tools and software are **not** included or redistributed in this repository. Users must obtain them separately under their respective licenses:

- **BepInEx** (https://github.com/BepInEx/BepInEx) — Licensed under the **GNU Lesser General Public License v2.1 (LGPL-2.1)**. `UnderrailModLoader.exe` includes optional runtime coexistence support when BepInEx is installed separately by the user.
- **Ghidra** (https://github.com/NationalSecurityAgency/ghidra) — Licensed under the **Apache License 2.0**. Used offline for binary/reverse-engineering research during development.
- **Microsoft .NET Framework 4.0 (`csc.exe`)** — Subject to Microsoft Windows / .NET Framework license terms. Used locally by `build.ps1` to compile the C# source files.
- **Underrail** (https://www.underrail.com/) — Proprietary software, Copyright Stygian Software. This project is an unofficial community mod framework and is not affiliated with or endorsed by Stygian Software. No game assets, binaries, or modified executables are distributed in this repository.
