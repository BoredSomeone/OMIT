# OMIT Asset License and External Components

## Definitions

- **Internal**: source code, assets and other content created by the author
  (BoredSomeone) for OMIT.
- **External**: source code, assets, fonts and packages created by others,
  included in or used by this repository.

| | Source code | Assets (images, etc.) |
|---|---|---|
| **Internal** | [LICENSE](LICENSE) (PolyForm Noncommercial 1.0.0) | Section 1 of this file (CC BY-NC 4.0) |
| **External** | Its own license (section 3) | Its own license (sections 2, 3) |

## 1. Internal assets — CC BY-NC 4.0

Copyright (c) 2026 BoredSomeone (https://github.com/BoredSomeone)

Internal images, sprites, tiles and other artwork
(mainly in `Assets/04_ArtAssets/` and `Assets/Images/`) are licensed under the
**Creative Commons Attribution-NonCommercial 4.0 International License**.
https://creativecommons.org/licenses/by-nc/4.0/

- Allowed: sharing, modifying, fan works and mods, for noncommercial purposes.
- Required: credit "OMIT by BoredSomeone" with a link to https://github.com/BoredSomeone/OMIT,
  and indicate if changes were made.
- Not allowed: commercial use.

External assets are NOT covered, even if they are in the folders above (see section 3).

### AI-generated assets

Some test assets were generated with AI tools. The author does not claim copyright
over purely AI-generated content; it is provided as is, without any warranty.

## 2. External fonts

Each font follows its own license.

| Font | Path | License |
|---|---|---|
| Zen Maru Gothic | `Assets/06_LocalizationData/01_JP/Zen_Maru_Gothic/` | SIL Open Font License 1.1 (`OFL.txt`) |
| Liberation Sans | `Assets/TextMesh Pro/Fonts/` | SIL Open Font License 1.1 (`LiberationSans - OFL.txt`) |
| Maplestory, NEXON Lv1 Gothic | `Assets/06_LocalizationData/00_KR/Nexon/` | NEXON typeface terms ([`Licenses/NEXON_Font_License.txt`](Licenses/NEXON_Font_License.txt)) — free incl. commercial use; font files must not be modified and redistributed, and must not be sold on their own. © NEXON Korea Corporation |

## 3. External source code, assets and packages

External content belongs to its respective owners and follows its own license.
It is NOT covered by LICENSE or section 1 of this file.

- **Source code**: external code, or code based on external code, is marked with a
  comment at the top of the file (or near the code) stating its origin and license.
  That license applies to the marked part instead of LICENSE.

  | File | Origin | License |
  |---|---|---|
  | `Assets/00_Scripts/Core/iniManager.cs` | [Ini](https://github.com/Enichan/Ini) © 2017 Emma Maassen | MIT ([`Licenses/Ini-MIT.txt`](Licenses/Ini-MIT.txt)) |

- **Assets**: the original license or terms are kept in the [`Licenses/`](Licenses/) folder
  or next to the asset (e.g. `OFL.txt`, `LICENSE.md`).
- **Packages**: UniTask, Serialized Dictionary, Newtonsoft.Json, etc. follow their own licenses.
- Paid assets (Odin Inspector, Console Pro) are not included in this repository.
- When distributing builds of OMIT or derivative works, include the `Licenses/` folder
  and the license files of the fonts, as required by their licenses.
- If you are unsure whether something is internal, do not assume it is available under
  LICENSE or CC BY-NC 4.0. Please ask via GitHub Issues first.
- If you are a rights holder and believe your work is used incorrectly, please open an
  issue and it will be corrected or removed.
