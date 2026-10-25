# Third-party notices

TNBot is licensed under the GNU Affero General Public License v3.0 (see `LICENSE`). It contains or
depends on the following third-party components.

## RSBot (upstream project)

- Source: https://github.com/SDClowen/RSBot
- License: GNU Affero General Public License v3.0
- TNBot is a derivative work of RSBot. Large parts of `Application/`, `Botbases/`, `Library/` and
  `Plugins/` originate from that project and remain under the AGPL-3.0.

## SDUI (vendored UI toolkit)

- Source: the RSBot/Silkroad tooling ecosystem by SDClowen (the upstream repository is no longer
  publicly reachable; the copy in `SDUI/` is vendored so the solution builds standalone).
- The vendored copy has no license file of its own. It is distributed here as part of an AGPL-3.0
  project; if you are a rights holder and want an explicit notice, please open an issue.

## Microsoft Detours

- `Library/TNBot.Loader.Library/Detours/detours.lib` — function hooking library used by the native
  loader.
- License: MIT

```
MIT License

Copyright (c) Microsoft Corporation.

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

## NuGet packages

| Package | License |
|---|---|
| Newtonsoft.Json | MIT |
| CommandLineParser | MIT |
| System.IdentityModel.Tokens.Jwt and Microsoft.IdentityModel.* | MIT |

The packages are restored by NuGet; their license files are part of the packages in the NuGet cache.

## Inter font

- `SDUI/Resources/InterFont.ttf`
- Inter by Rasmus Andersson, licensed under the SIL Open Font License 1.1
  (https://scripts.sil.org/OFL).

## Game data

TNBot does not include any Silkroad Online client files. The bot reads `media.pk2`, `data.pk2` and
related archives from a client installation owned by the user.
