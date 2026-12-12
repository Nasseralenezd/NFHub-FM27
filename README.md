<div align="center">

# NFHub for FM27

**True CA / PA for every player, and a search over every player and staff member in Football Manager 27.**

[![Latest release](https://img.shields.io/github/v/release/Nasseralenezd/NFHub-FM27?label=release&color=0D69A5)](https://github.com/Nasseralenezd/NFHub-FM27/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Nasseralenezd/NFHub-FM27/total?color=0D69A5)](https://github.com/Nasseralenezd/NFHub-FM27/releases)
![Football Manager 27](https://img.shields.io/badge/Football%20Manager-27-0D69A5)
![BepInEx 6](https://img.shields.io/badge/BepInEx-6%20IL2CPP-555)
![Windows](https://img.shields.io/badge/platform-Windows%20(Steam)-555)

[![Download](https://img.shields.io/badge/Download%20latest%20release-0D69A5?style=for-the-badge)](https://github.com/Nasseralenezd/NFHub-FM27/releases/latest)

[Features](#features) · [Install](#install) · [How to use](#how-to-use) · [Settings](#settings) · [Updates](#updates) · [FAQ](#faq) · [Build from source](#build-from-source)

</div>

---

FM27 hides a player's real Current Ability (CA) and Potential Ability (PA) behind stars and scout opinions. NFHub
shows the true numbers on FM's own screens, and adds an **NFHUB** tab to the top bar: one search over every player
and staff member in your save, with filters, presets and sorting on any column.

The mod only **reads** the game. It never writes to memory and never changes your save.

## Features

### 📊 True CA / PA on FM's own screens
- **Player profile:** CA / PA tiles in the header, coloured by tier (gold 170+, green 150+, light green 130+,
  yellow 110+, orange 90+, red under 90).
- **Projected attributes:** click PA (or press `Ctrl` + `F6`) to see the player's attributes estimated at his PA,
  plus his hidden attributes (consistency, important matches, injury proneness, personality values…).
- **Player tables:** the Player Database, squad and scouting lists show the true CA and PA in place of FM's star
  estimate. Sorting by **Ability** or **Potential** orders the rows by the true values.
- **Role and position numbers:** FM's role stars get their number (20 = 5 stars), and FM's pitch dots on the
  profile, the player card and the Training screen show position ratings 1–20.
- **Staff attribute numbers:** where FM shows a staff attribute as a word (Good, Competent…), you see its true 1–20
  value instead, in NFHub's attribute colours: on the staff profile, its hover card, staff tables (Club › Staff,
  job applicants) and the coach panel of Training › Coach Assignments.
- **Staff CA / PA:** a staff member's true CA / PA tiles in the header of FM's staff profile.
- **Coach Assignments:** every training cell with stars shows them as a number next to them (3.5 = three and a half
  stars).
- **Newgens:** FM's player profile shows a **NEWGEN** tag after the CA of every player FM generated.

### 🔍 NFHub search
| Mode | What it searches |
|---|---|
| **PLAYERS** | Every player in the database (over 120,000 in a normal save) |
| **STAFF** | Every staff member, rated for each of FM's 24 staff jobs |
| **CLUB** | The club you manage: your squad, players loaned in, and your players out on loan |

- **Filters:** age, CA, PA, growth, preferred foot, positions on a pitch, up to 6 attribute minimums (all 54,
  hidden ones included), personality labels, contract ending, free agents, transfer listed, listed for loan.
- **Tabs:** up to 8, each with its own list, filters, sort and open player or staff page. **+ New tab** opens one,
  a click switches, × closes. FM's NFHUB button opens the person in his own tab, so your list stays.
- **Nationality › League › Club** in one tree: pick a nation, a league or a single club.
- **MEN / WOMEN / ALL:** search men only, women only, or both. The league and club tree follows your choice.
- **Presets** in one click: Wonderkids, Young newgens, Hidden gems, Best now, FM underrates, Two-footed, Contract
  ending, Transfer listed, Loan listed, Pro youngsters, Reliable. Staff: Best managers, Top coaches, Top scouts, Young
  talents.
- **Newgens:** an **N** tag marks every player FM generated (regens and youth intakes), a **Newgens only** switch in
  FILTERS keeps just them, and the player page says NEWGEN. The PERSONALITY filter offers FM's newgen-only labels
  (Slack, Casual, Temperamental…).
- **Role search:** in FILTERS, under POSITIONS, click positions and pick a tactic role (in or out of possession). The
  list keeps the players who can play it, best first, with a **ROLE** column: the role ability on the CA scale, the
  position he plays it best from, and a blue ≈ estimate of FM's 1–20 role number for your team. "Role ability at
  least" (100+ to 160+) keeps only players already good in the role.
- **Sort any column:** name, age, position, club, nation, CA, PA, FM's own PA estimate, growth, contract, value.
- **PLAYING TIME:** the playing time agreed in each player's contract (Star Player, Regular Starter, Squad Player…),
  read from memory for every player, also those FM's scouts don't know yet (FM shows "Scouting Required"), in
  FM's own words. Click the header to sort by it, in FM's order (Star Player first). A player out on loan shows
  his own club's contract with an **L** tag after it (FM itself says "Out On Loan" for your own loaned-out players).
- **FM underrates:** players whose true PA is well above what FM's scouts believe.
- **TRAINING ROLES (staff):** pick one of FM's nine trainings (Attacking, Defending and Possession, each Tactical or
  Technical; Goalkeeping; Fitness; Set Pieces) and every coach in the game is listed best first, with the stars FM's
  Coach Assignments screen would give him for that training alone (FM gives fewer to a coach on several) and the
  1-20 number behind them. Add a job (First-team coach…) to
  keep only those, or "Stars at least" to keep 4-star coaches and up. The staff page lists all nine.
- **Player detail:** attributes, position pitch, FM's role ratings, contract, personality, and the photo from
  your face pack. No photo in the pack (newgens)? NFHub shows the face FM itself draws for that player, the same as
  on FM's profile. Click the name to open FM's own profile.
- **Fast:** the list is read when a save loads (a few seconds), then every search is instant. Opening NFHub in a new in-game
  month reads it again in the background, so new youth players join.

### 🎨 Fits your skin
- Made to match **Jonukas Skin Enhanced**, on its dark and light looks. NFHub uses FM's own fonts, scroll bars and
  icons, so other skins paint it too.
- A **Classic** dark look is there if you prefer it (`HubLook = Classic`).

### 🖼️ Face packs
- Player photos come from any face pack FM shows (DF11, Cut-Out and others, PNG or JPG). NFHub finds it by
  itself in FM's graphics folder, `Documents\Sports Interactive\Football Manager 27\graphics`, even if you moved
  FM's user folder.
- **No photo in your pack?** The player and staff pages show the face FM itself draws for that person (newgens,
  generated staff), the same as on FM's profile.

### 🔄 Updates by itself
- Checks GitHub when FM starts. A new version is downloaded, checked, and installed at your next game start.

## Install

1. Download **`FM27CAPA-<version>.zip`** from the [latest release](https://github.com/Nasseralenezd/NFHub-FM27/releases/latest).
   If you don't have BepInEx yet, download **`BepInEx-6-be791-for-FM27.zip`** too.
2. Close FM and open the game folder. In Steam: right-click **Football Manager 27** › **Manage** › **Browse local files**.
   It is usually `C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27`.
3. **No BepInEx yet?** Unzip `BepInEx-6-be791-for-FM27.zip` into the game folder. You should then see `winhttp.dll`,
   `doorstop_config.ini`, a `dotnet` folder and a `BepInEx` folder next to `fm.exe`.
4. Unzip **`FM27CAPA-<version>.zip`** into the game folder too. It puts the mod at
   `BepInEx\plugins\FM27CAPA\FM27CAPA.dll`.
5. Start FM and load a save.

> [!NOTE]
> The first start with BepInEx takes a few minutes longer while it prepares itself. That only happens once.

> [!TIP]
> Already using a BepInEx mod for FM27, such as Jonukas Skin Enhanced? Then you have BepInEx: skip step 3.

### Requirements

- Football Manager 27 on **Steam, Windows**, kept up to date. Made on FM 27.1.1.
- BepInEx 6 (IL2CPP), build be.791 or later. The release includes a ready-to-use copy.

## How to use

1. **Load a save.** The player list is read once, a few seconds after the save loads.
2. **Open a player's profile** to see his CA / PA tiles. Click PA for his projected attributes.
3. **Click NFHUB** in the top bar (after CLUB) to search.
   - Type a name, or click **FILTERS** for the big filter screen. Its **FIND** box searches everything in it:
     "pace" finds the attribute, "fra" finds France, "wonder" the Wonderkids preset.
   - Click a column header to sort. Click a row for the player's details.
   - Active filters show as chips under the top bar. **×** removes one, **Clear all** removes them all.
4. Press `Esc` or **× Close** to go back to FM.

| Shortcut | Action |
|---|---|
| `Ctrl` + `F6` | Projected attributes on the open player profile |
| `Esc` | Close NFHub or its filter screen (in a number box: cancel the number you typed) |
| `Ctrl` + `F7` / `Ctrl` + `F8` | Write troubleshooting dumps to the log (only if asked) |

> [!TIP]
> Save your game before trying something new, just in case.

## Settings

Settings are in `BepInEx\config\local.fm27.capa.cfg`, made at the first start. Open it with Notepad while FM is
closed. NFHub's own buttons (ROWS, MEN / WOMEN / ALL, Look) save their choice here too.

| Setting | What it does | Default |
|---|---|---|
| **ShowProfileBadge** | CA / PA tiles on the player profile | `true` |
| **ShowInTables** | CA / PA in FM's player tables | `true` |
| **UseAbilityColumns** | Show the true CA / PA in FM's Ability and Potential columns. `false`: next to the position instead | `true` |
| **SortByTrueValues** | Sorting by Ability / Potential uses the true values | `true` |
| **ShowHub** | The NFHUB tab in the top bar | `true` |
| **OpenProfileFromHub** | Clicking a name in NFHub opens FM's profile. `false`: it only copies the name | `true` |
| **HideBoardInStaffSearch** | Leave board members (chairman, owner, director…) out of the staff search | `true` |
| **HubGender** | `Men`, `Women` or `All` | `Men` |
| **HubRowsPerPage** | Rows per page: 20, 50, 100 or 200 | `100` |
| **HubRoleRatings** | FM's role ratings in the player detail | `true` |
| **RoleNumbersInProfile** | Numbers next to the stars of FM's role table | `true` |
| **PositionNumbersInProfile** | Position numbers on FM's pitch dots | `true` |
| **StaffAttributeNumbers** | True 1–20 numbers in place of the words on FM's staff screens, and the star numbers on Coach Assignments | `true` |
| **FmFaces** | No face pack photo of a person: show the picture FM shows on its profile (the face FM draws for newgens) | `true` |
| **FacepackFolder** | Your face pack folder(s), separated by `;`. Empty: found by itself | *(empty)* |
| **RereadListMinutes** | `0`: read the player list once per save load. A number: read it again when it is that many minutes old | `0` |
| **HubLook** | `Skin` (fits Jonukas Skin Enhanced) or `Classic` | `Skin` |
| **SkinPalette** | `Auto` follows your skin's light or dark look, or force `Dark` / `Light` | `Auto` |
| **CaPaColours** | `Tiers` (NFHub's colours) or `Attributes` (your FM attribute colours) | `Tiers` |
| **CheckForUpdates** | Look for a new version when FM starts | `true` |
| **LogChannels** | Troubleshooting only: log every data request FM's screens make (slow) | `false` |

## Updates

About 15 seconds after FM starts, NFHub asks GitHub whether a newer release is out. The **refresh** button in
NFHub's top bar checks at any time.

1. A newer `FM27CAPA.dll` is downloaded from this repo's release.
2. It is checked against the SHA-256 published with the release, its size and its name. A file that doesn't match
   is never used.
3. It is put in place for your next start. A note at the top right of FM says **"restart the game to install it"**,
   and the NFHUB tab gets a gold dot.

The game you are playing keeps the old version until you restart. To turn the check off, set `CheckForUpdates = false`.

## Uninstall

- **The mod:** delete the folder `BepInEx\plugins\FM27CAPA` in the game folder.
- **BepInEx too** (only if no other mod uses it): delete `winhttp.dll` from the game folder.

## FAQ

<details>
<summary><b>Does it change my save?</b></summary>

No. The mod only reads the game's memory and never writes to it. Your save stays exactly as FM made it.
</details>

<details>
<summary><b>Is this the In-Game Editor?</b></summary>

No. It doesn't unlock or change the paid In-Game Editor, and it can't edit players. It only shows numbers the game
already has.
</details>

<details>
<summary><b>CA / PA shows "–". Why?</b></summary>

Load a save first: the list is read when a save loads. After an FM update the game's memory layout can change. The
mod then checks itself against what FM shows on the profile and switches itself off rather than show wrong numbers.
A new release will fix it.
</details>

<details>
<summary><b>Why is NFHub's PA different from FM's potential stars?</b></summary>

FM's stars and its wonderkid lists use what your scouts *believe* the potential is. NFHub shows the real one. The
**FM PA** column shows FM's own estimate next to it, and the **FM underrates** preset lists the biggest gaps.
</details>

<details>
<summary><b>No player photos in NFHub</b></summary>

NFHub looks for face packs in FM's graphics folder: `Documents\Sports Interactive\Football Manager 27\graphics`, or
the user folder of your last save if you moved it. If your pack is somewhere else, set `FacepackFolder` to its
folder. A player whose id has no picture in your pack has no photo in FM either. Newgens are the exception: FM
draws their face, and NFHub shows it too (`FmFaces`).

A newgen shows only initials? NFHub takes FM's picture from an FM screen that shows a person's picture, like the
Portal or a player's profile. The first time after starting FM, open NFHub from such a screen. If you opened it from
another screen, close NFHub and open it again from one of those.
</details>

<details>
<summary><b>NFHub looks odd with my skin</b></summary>

The Skin look is made for Jonukas Skin Enhanced. With another skin, try `HubLook = Classic`, or the **Look** button
in NFHub's top bar (it applies at the next start).
</details>

<details>
<summary><b>Something went wrong. What should I send?</b></summary>

Open an [issue](https://github.com/Nasseralenezd/NFHub-FM27/issues) and attach these files from the game folder:

- `BepInEx\plugins\FM27CAPA\diag\capa.log` (this game), and `capa-1.log` / `capa-2.log` next to it (the two games
  before) if the problem happened earlier
- `BepInEx\LogOutput.log`
</details>

## Build from source

**You need:** Football Manager 27 with BepInEx 6 installed and started once (that generates the interop
assemblies the mod compiles against), and the Visual Studio 2022 Build Tools (Roslyn `csc`). The scripts run in
Git Bash and PowerShell.

```powershell
git clone https://github.com/Nasseralenezd/NFHub-FM27.git
cd NFHub-FM27
bash build.sh                    # compiles bin\FM27CAPA.dll against the game's .NET 6
powershell -File install.ps1     # waits for FM to close, then copies it into BepInEx\plugins\FM27CAPA
```

Game in another folder? Set `FM27_DIR`. Build Tools somewhere else? Set `CSC` to the path of `csc.exe`.

How the mod reads the game and how each feature works is in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

### Tech stack
| Part | What it uses |
|---|---|
| Mod loader | [BepInEx 6](https://github.com/BepInEx/BepInEx) (IL2CPP, Il2CppInterop) |
| Hooks into FM | [HarmonyX](https://github.com/BepInEx/HarmonyX) |
| UI | FM's own Unity UI Toolkit, with FM's style classes so skins paint it |
| Game data | Read-only memory reads in FM's own process, checked against FM's screens |
| Language | C# |

---

<sub>NFHub is a fan-made mod. It is not made by or affiliated with Sports Interactive or SEGA. Football Manager is
a trademark of Sports Interactive / SEGA. BepInEx is free software under the LGPL 2.1.</sub>
