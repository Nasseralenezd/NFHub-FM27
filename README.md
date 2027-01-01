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
- **Projected attributes in FM's own panel:** click the PA tile (or press `Ctrl` + `F6`). Each attribute in FM's
  attribute panel then gets a small second number after FM's own, like `12 ›17`: where that attribute could be when
  the player reaches their PA. It is an estimate, because FM doesn't store future attributes. An attribute that won't
  grow gets no second number. Click PA again to hide the numbers. They stay on while you step through players with
  FM's arrows, and go off when you load another save or restart FM. When nothing can show, the tile says why, for
  example "No growth (age 31)", "PA not above CA" or "Window too narrow". Want the old pop-up with the projected and
  hidden attributes (consistency, important matches, injury proneness, personality values…)? Set
  `PaTileClick = Popup`. The pages without FM's attribute panel (Personal, Contract, Transfer) always open that pop-up.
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
| **LIST** | Your own list: the players you want to scout or buy (see [Your list](#-your-list)) |

Next to them, **NOTE** opens a page to write on (see [Your note](#-your-note)).

- **Filters:** age, CA, PA, growth, CA change, preferred foot, positions on a pitch, up to 6 attribute minimums (all 54,
  hidden ones included), personality labels, contract ending, free agents, transfer listed, listed for loan, too good
  for club (CA at least your club's level, at a weaker club; with no club of yours: CA 15+ above their own club).
- **An attribute now, or at PA:** each attribute minimum has a **CA | PA** switch. **CA** counts what the player has today.
  **PA** counts what they could reach at their PA: the number after the arrow on NFHub's player page. "Corners 12+ at PA"
  finds everyone who has 12 already or could get there. It is an estimate, because FM doesn't store future attributes.
  From age 28 NFHub expects no more growth, so PA then counts the value now too. Attributes that don't grow with
  ability (Determination, the hidden ones, the feet, personality) have no switch.
- **Tabs:** up to 8, each with its own list, filters, sort and open player or staff page. **+ New tab** opens one,
  a click switches, × closes. FM's NFHUB button opens the person in their own tab, so your list stays. **Close other
  tabs** at the end of the tab row (with 2 or more tabs) keeps only the one shown. Your tabs come back when you start
  FM again: each save opens with the tabs you left in it (see "Your presets, tabs and list are kept" below).
- **Nationality › League › Club** in one tree: pick a nation, a league or a single club.
- **MEN / WOMEN / ALL:** search men only, women only, or both. The league and club tree follows your choice.
- **Presets** in one click: Wonderkids, Young newgens, New youth, Hidden gems, Best now, Too good for club, FM
  underrates, Two-footed, Contract ending, Transfer listed, Loan listed, Pro youngsters, Reliable, Risers, Fallers,
  Young risers, Fading veterans. Staff: Best managers, Top coaches, Top scouts, Young talents.
- **Your own presets:** set the filters and sort you want, then press **Save as preset** at the top of FILTERS, next
  to Reset all. The name box always starts with a new name made from your filters, such as "Age up to 21, PA 160+",
  even when one of your presets is lit: press **Save** or `Enter` to keep it as a new preset, or type your own (up to
  24 letters). Your presets show under **MY PRESETS** in FILTERS › BASICS › PRESETS, below the presets above: one click applies
  one.
  - Up to 20 player presets and 20 staff presets. Typing a name you already use turns **Save** into **Replace**, which
    replaces that preset.
  - **Delete:** click **×** next to it. It turns into **Delete?** for 4 seconds; click it again to delete.
  - **Rename:** click the preset so it lights up, press **Save as preset**, type the new name and press **Rename**.
  - A preset keeps the filters and the sort. It doesn't keep the name box, MEN / WOMEN / ALL, or a **Like** player from
    Similar players.
  - All your saves share them. Clubs, leagues and nations are found again by their names in each save. One that isn't
    in that save is left out, and an amber note says so: "Leeds United isn't in this save - shown without its club
    filter". A name that matches more than one club (or league, or nation) in that save is left out too, with its own
    note ("… matches 2 clubs in this save - shown without its club filter; pick it again"). Replacing a preset in a save
    that lacks one of its clubs keeps that club in it, for the saves that have it.
- **Newgens:** an **N** tag marks every player FM generated (regens and youth intakes), a **Newgens only** switch in
  FILTERS keeps just them, and the player page says NEWGEN. The PERSONALITY filter offers FM's newgen-only labels
  (Slack, Casual, Temperamental…). After a youth intake, the **Intake radar** counts the new ones (see Risers and
  fallers).
- **Role search:** in FILTERS, under POSITIONS, click positions and pick a tactic role (in or out of possession). The
  list keeps the players who can play it, best first, with a **ROLE** column: the role ability on the CA scale, the
  position they play it best from, and a blue ≈ estimate of FM's 1–20 role number for your team. "Role ability at
  least" (100+ to 160+) keeps only players already good in the role.
- **Similar players:** press **Similar players** on a player's page. A new tab lists the players whose strong and
  weak points are most like the player's, most alike first, with a **SIMILAR** column (the 200 closest). 100% = the same strong
  and weak points; each 1–20 point apart on average takes 10% off. Level isn't in the %: see CA and PA. The weights
  come from the roles the player plays at that position, and keepers are only compared with keepers. The tab starts
  with chips you can remove with ×: **Like** (the player), their position, a PA floor (their CA − 20) and, for a
  winger, their stronger foot. Looking for the cheapest look-alike? Click **VALUE** twice on the Similar list (lowest first).
  If Compare is empty, the player also becomes the first one in Compare.
- **Compare:** press **+ Compare** on up to 3 player pages, then **COMPARE (n)** in the top bar. The players stand
  side by side: CA, PA, growth, how alike they are to the first one, every attribute (hidden ones too), feet and
  personality. A box marks the best in each row, and "Best in" counts them. Bright captions are the key attributes
  for the first player's roles. The value shows only for players whose value NFHub has already seen (on their page or
  in a list); otherwise "–". **Open page**, **Remove**, **Clear**; `Esc` or **‹ Back** returns to what was under it.
- **Sort any column:** name, age, position, club, nation, CA, PA, CA change, FM's own PA estimate, growth, contract,
  value.
- **PLAYING TIME:** the playing time agreed in each player's contract (Star Player, Regular Starter, Squad Player…),
  read from memory for every player, also those FM's scouts don't know yet (FM shows "Scouting Required"), in
  FM's own words. Click the header to sort by it, in FM's order (Star Player first). A player out on loan shows
  their own club's contract with an **L** tag after it (FM itself says "Out On Loan" for your own loaned-out players).
- **FM underrates:** players whose true PA is well above what FM's scouts believe.
- **TRAINING ROLES (staff):** pick one of FM's nine trainings (Attacking, Defending and Possession, each Tactical or
  Technical; Goalkeeping; Fitness; Set Pieces) and every coach in the game is listed best first, with the stars FM's
  Coach Assignments screen would give that coach for that training alone (FM gives fewer to a coach on several) and the
  1-20 number behind them. Add a job (First-team coach…) to
  keep only those, or "Stars at least" to keep 4-star coaches and up. The staff page lists all nine.
- **Player detail:** attributes, position pitch, FM's role ratings, contract, personality, and the photo from
  your face pack. No photo in the pack (newgens)? NFHub shows the face FM itself draws for that player, the same as
  on FM's profile. Click the name to open FM's own profile. The page reads the player's numbers live (when it opens
  or NFHub opens, then every 30 seconds), like the CA on FM's profile. If their CA or PA changed since the list was read, a small line
  under CURRENT ABILITY says so, e.g. "list 103 · read 7 Aug": the list, its filters and its sorts still use 103
  until the list is read again (**Read again**, or a new in-game month).
- **Fast:** the list is read when a save loads (a few seconds), then every search is instant. Opening NFHub in a new in-game
  month reads it again in the background, so new youth players join. **Read again** in the top bar (next to the match
  count) reads it again now, without loading the save again (at most every 20 seconds). The note next to it says when
  the list was read.

### 📋 Your list
A place for the players you want to scout or buy.

- **Add a player:** open the player in NFHub and press **+ Add to list** at the top of the page. The button then says **Remove from
  list**, which takes the player off again.
- **See the list:** click **LIST** in the top bar, next to CLUB. It works like the other modes: sort by any column,
  use FILTERS on it, click a row to open the player, and step through the list with **‹ ›** on the page. Men and women
  can be on it together, so MEN / WOMEN / ALL isn't shown there.
- **One list per save,** up to 200 players. It is saved at once and is there again when you start FM. Older and newer
  saves of the same career share it. So do saves NFHub can't tell apart (for example with `HubHistory = false`): the
  top line then says "Shared list".
- **It is NFHub's own list.** FM's shortlist isn't read or changed, and nothing is written into your save.
- **A player who leaves the game** (retired, for example) isn't shown any more. The line at the top says how many
  ("1 more not in the game now"). They stay on the list, in case they come back, without taking one of the 200 places
  (250 in all).
- **Where it is:** `list.txt` in the `nfhub` folder (below). Players are kept by FM's ID number and a check number, never
  by name. To start over (all saves), delete `list.txt` while FM is closed. NFHub knows a save by its folder in
  `history`, which keeps the 20 saves played last. If that folder is gone, the save may start with an empty list.

### 📝 Your note
Click **NOTE** in the top bar, next to LIST, then click in the box and type anything you want.

- **The same note in all your saves,** up to 10,000 characters. It isn't tied to a career, and nothing is written into your save.
- **It saves by itself:** a second after you stop typing, and when you close the page. The line at the top says "saved".
- **Leave it** with **‹ Back**, NOTE again or any other tab. `Esc` leaves the text box first and closes the page the second
  time. What you typed stays.
- **Where it is:** `note.txt` in the `nfhub` folder (below). Delete it while FM is closed to start over.

**Your presets, tabs, list and note are kept** in the `nfhub` folder inside the mod's folder (`BepInEx\plugins\FM27CAPA\nfhub`).
If NFHub can't write there, it uses `%LOCALAPPDATA%\FM27CAPA\nfhub`.

- **Tabs come back per save.** Each save opens with the tabs you left in it: their lists, filters, sorts, the place in
  the list and the player or staff page that was open. A page waits until the player list is read, then opens. A new
  save starts with one plain tab. Saves NFHub can't tell apart (for example with `HubHistory = false`) share one set of
  tabs. NFHub keeps the tabs of up to 40 saves (the one used longest ago goes first).
- **When they are saved:** presets at once. Tabs when you switch, open or close a tab, when you close NFHub, and every
  minute while NFHub is open. If FM is closed while NFHub is open, at most the last minute of changes is lost.
- **Loading another save without restarting FM:** the old save's tabs are saved first and stay shown until the new
  save's list is read. Then the new save's own tabs take their place (none saved: one plain tab). Only tabs you opened
  or changed after loading it are kept: they stay first, with the new save's saved tabs after them (up to 8), or they
  become its tabs when it has none. Old tabs you only clicked between or closed don't count as changed. Club, league
  and nation picks are found again by name in the new save (before, a Leeds United pick could turn into another club).
  A pick that isn't in that save is left out, with a note.
- **What is in them:** `presets.txt` (your presets) and `tabs.txt` (the tabs) are text files, like `list.txt` and `note.txt`. Presets keep their
  names, their filters and the names of their clubs, leagues and nations. In the tabs, people (an open page, the marked
  row, a Similar players target) are kept by FM's ID number and a check number, never by name. The text you typed in
  the name box and in the FIND box of FILTERS is kept as typed (the name box only with the tab's filters, not in its
  list name), and a tab's list name can name a player ("Like Haaland").
- **Safe:** NFHub keeps a copy of each file as it was when you started FM (`.bak`). A damaged file is kept as `.bad`,
  and the last good copy is used.
- **Updates keep them.** Deleting the mod folder deletes them. To start over, delete `presets.txt` or `tabs.txt` while
  FM is closed. `HubKeepTabs = false` turns the tabs part off (your presets are kept either way).

### 📈 Risers and fallers
Whose CA went up, and whose went down? NFHub keeps a reading of every player's CA, about one per in-game month, and
compares.

- **Turn it on:** in FILTERS › BASICS › CA CHANGE · YOUTH set **CA change** to **Show**, **Risers** or **Fallers**
  (PLAYERS and CLUB, not staff). A **CHANGE** column after PA shows each player's CA now minus their CA in NFHub's earlier reading of the same
  save: green went up, orange or red went down. **–** means no value: the player is new since that reading (a youth intake, for
  example), or NFHub didn't read them then. **By at least** sets how big a rise or fall must be. Click the CHANGE header
  to sort.
- **Compared with:** NFHub's first reading of this save ("since first seen"). With `HubChangeMonths` = 1, 3 or 12 it is
  the reading about that many in-game months back. The line above the list names the date.
- **When readings are taken:** whenever NFHub reads the player list: when a save loads, when you open NFHub in a new
  in-game month, and when you press **Read again**.
- **The first time you load a save, there is nothing to compare yet.** CHANGE shows "–" and Risers / Fallers are empty.
  Changes show once the first reading is at least 7 in-game days old: play on a week or more, then press **Read again**
  (or open NFHub in the next in-game month).
- **Tip:** do you have an older save of the same career? Load it once, then load your current save. The older reading
  counts at once.
- **Presets** in FILTERS › BASICS › PRESETS: **Risers** (biggest rise first), **Fallers** (biggest fall first), **Young risers**
  (21 and under), **Fading veterans** (29 and over, CA 120 and up, biggest fall first).
- The player page shows the change next to CURRENT ABILITY ("+6 since Jul 2027"), and Compare has a CA change row.
- A long injury lowers CA too, so a faller isn't always a player in decline. The same goes for attributes such as Pace.

**Attribute changes on NFHub's player page:** which attributes went up, and which went down?

- **Turn it on:** click **Changes** on the ATTRIBUTES heading of a player's page, or click the CA change next to
  CURRENT ABILITY ("-12 since Jul 2026"). Each attribute then shows its change on FM's 1–20 scale since NFHub's
  attribute reading of the same save, right after its value: `+2` in green went up, `-1` in orange (red from `-2`)
  went down, nothing means the same.
  The hidden attributes and the feet get them too, for example `L 12 (+1)`. The note under the attributes counts how
  many went up, down or stayed the same, and names the date.
- **Click Changes again** to turn it off and get the arrows to PA back (they are hidden while Changes is on). Your
  choice stays while you step through players and switch tabs, also for players 28 and older.
- **The first time you load a save, there is nothing to compare yet.** The first time NFHub reads the player list of
  a save (when it loads, with **Read again**, or when you open NFHub in a new in-game month), it keeps the save's
  first attribute reading. Changes show from 7 in-game days after it: play on a week or more, then press **Read
  again**. Until then the **Changes** button is dimmed and a note says from which date changes will show.
- **Its own date:** attribute changes count from NFHub's attribute reading and CHANGE from its CA reading, and the two
  can have different dates. The note under the attributes names the date Changes counts from.
- A player who is new since that reading (a youth intake, for example) has no earlier attribute reading, so their
  page shows no changes.

**Intake radar:** who did FM's youth intakes bring, in your league and in every other one?

- **The top bar says it:** after an intake, a third line under the in-game date reads, for example, "214 new youth
  since 13 Jul · best PA 171: J. Smith (Ajax)". Click it: a new tab opens with them, best PA first (or the radar's tab,
  if it is already open). The line goes away once you have opened them, and comes back when there are more or other ones
  (or when you start FM again).
- **It counts the players NFHub has read.** After an intake, press **Read again** to count them now. Otherwise the
  line shows the next time NFHub reads the list (when a save loads, or when you open NFHub in a new in-game month).
- **New youth** are newgens aged 16 or younger that FM made after NFHub's reading of last month (the last reading of this save before the
  current in-game month, or the save's first reading). So the date it counts from stays the same all month, also after
  you load the save again (unless you load an older save of this career from before this month). The count grows when
  more youth arrive later in the month. FM also makes older newgens all season (most are 22 or older); those don't
  count.
- **Any league, any club:** the same filter is the **New youth** switch in FILTERS › BASICS (CA CHANGE · YOUTH, next
  to Newgens only) and the **New youth** preset. Pick a league in the tree to see just its intake, or use it in CLUB for one club's.
- **The first time you load a save there is nothing to count from yet.** NFHub needs its reading of the save from an
  earlier in-game day: play on a day or more, then press **Read again** (or load the save, or open NFHub in a new
  in-game month). It needs `HubHistory` on.

**Where the readings are kept:** in the `history` folder inside the mod's folder (`BepInEx\plugins\FM27CAPA\history`).
If NFHub can't write there, it uses `%LOCALAPPDATA%\FM27CAPA\history`. No names are kept: only ID numbers, CA, PA,
birth dates and, in the attribute readings, the attributes.

- **Size:** a CA reading is about 0.4 MB for a database of 100,000 players (about 0.1 MB for a small database, 0.7 MB
  for a very big one), so about 15 MB for a save played over several seasons. The attribute reading is one file per
  save: about 0.6 MB for a small database, up to about 7 MB for a very big one.
- **NFHub cleans up by itself:** for each save it keeps the newest 36 in-game months (counted back from the date of the
  save you play) and its first reading, and it keeps the readings of at most 20 saves (the one played longest ago goes
  first). The 36-month rule never removes the attribute reading. After an FM update that NFHub
  doesn't know yet, it keeps all months of a save until NFHub is updated too. With `HubChangeMonths` = 1, 3 or 12, NFHub keeps one
  attribute reading per in-game month too, but only the first one and the newest few (the setting + 2).
- **Updates keep it.** Deleting the mod folder deletes it. To start over, delete the `history` folder (all saves).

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

- Football Manager 27 on **Steam, Windows**, kept up to date. Made on FM's update of 15 December 2026.
- BepInEx 6 (IL2CPP), build be.791 or later. The release includes a ready-to-use copy.

## How to use

1. **Load a save.** The player list is read once, a few seconds after the save loads.
2. **Open a player's profile** to see their CA / PA tiles (also on its Personal, Contract and Transfer pages). Click PA to see the projected attributes in FM's own
   attribute panel; click it again to hide them.
3. **Click NFHUB** in the top bar (after CLUB) to search.
   - Type a name, or click **FILTERS** for the big filter screen. Its **FIND** box searches everything in it:
     "pace" finds the attribute, "fra" finds France, "wonder" the Wonderkids preset.
   - FILTERS › BASICS has five sections: AGE · ABILITY, CA CHANGE · YOUTH, CLUB · CONTRACT, PERSONALITY and PRESETS
     (STAFF shows AGE · ABILITY and PRESETS). A section with filters on says how many ("2 active"), and its **Clear**
     turns just those off. A **?** at the end of a row opens a short note about it.
   - Click a column header to sort. Click a row for the player's details.
   - Active filters show as chips under the top bar. **×** removes one, **Clear all** removes them all.
4. Press `Esc` or **× Close** to go back to FM. Going to another FM screen (a top-bar tab, FM's Back) closes NFHub
   too. FM's own menus, such as the gear menu (Save, Quit…), open over NFHub.

| Shortcut | Action |
|---|---|
| `Ctrl` + `F6` | Projected attributes on the open player profile (the same as clicking PA) |
| `Esc` | Close NFHub, its filter screen or Compare (in a number box: cancel the number you typed; in the name box: leave the box, the name stays; with **Save as preset** open: close that first; with one of FM's menus open: FM closes its menu, NFHub stays) |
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
| **HubSimilarCompare** | The **Similar players** and **+ Compare** buttons on the player page, and **COMPARE (n)** in the top bar | `true` |
| **HubSimilarTop** | How many of the most alike players a Similar list keeps. `0`: all that pass the filters | `200` |
| **HubHistory** | Risers and fallers, attribute changes and the intake radar: keep CA and attribute readings of your saves and show the changes. `false`: nothing is read, kept or shown | `true` |
| **HubChangeMonths** | What CHANGE and the player page's **Changes** compare with. `0`: NFHub's first reading of the save. `1`, `3` or `12`: the reading about that many in-game months back | `0` |
| **HubHistoryMonthlyRead** | Also read the player list by itself when a new in-game month starts. `false`: only when a save loads, when NFHub opens in a new month, or with **Read again** | `false` |
| **HubKeepTabs** | Your NFHub tabs come back when you start FM again, one set per save (kept in the `nfhub` folder). `false`: every start begins with one plain tab, and the tab file isn't read or written. Your own presets are kept either way | `true` |
| **RoleNumbersInProfile** | Numbers next to the stars of FM's role table | `true` |
| **PositionNumbersInProfile** | Position numbers on FM's pitch dots | `true` |
| **PaTileClick** | What a click on the PA tile (and `Ctrl` + `F6`) does. `Panel`: projected numbers in FM's own attribute panel, on and off (on the Personal, Contract and Transfer pages: the pop-up). `Popup`: always the old pop-up with the projected and hidden attributes | `Panel` |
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
   and the NFHUB tab gets a gold dot. While NFHub is open, the note is hidden and NFHub's top bar says it instead.

The game you are playing keeps the old version until you restart. To turn the check off, set `CheckForUpdates = false`.

## Uninstall

- **The mod:** delete the folder `BepInEx\plugins\FM27CAPA` in the game folder. The CA readings of Risers and fallers
  and your own presets, tabs and list are in it and go with it. If NFHub had to keep them in `%LOCALAPPDATA%\FM27CAPA`
  (`history`, `nfhub`), delete that folder too.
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
<summary><b>CHANGE shows "–" and Risers is empty</b></summary>

NFHub needs an earlier reading of the same save, at least 7 in-game days older. The first time you load a save there
is only one. Play on a week or more and press **Read again** (or open NFHub in the next in-game month), or load an
older save of the same career once. The line
above the list (and FILTERS › BASICS) says what NFHub is waiting for.
</details>

<details>
<summary><b>The Changes button on the player page is dimmed</b></summary>

NFHub needs an attribute reading of the same save that is at least 7 in-game days older. The first time you load a
save there is none yet: NFHub keeps the first one when it first reads the player list. The words next to the
button and the note under the attributes say from which date changes show. Play on a week or more and press
**Read again**. A player who is new since that reading has no earlier attribute reading, so their page stays dimmed.
</details>

<details>
<summary><b>I clicked PA and no numbers show in FM's attribute panel</b></summary>

Look at the PA tile: it says why. "No growth (age 31)": from 28, FM's own estimate expects no more growth. "PA not
above CA": the player is at their potential. "Window too narrow": there is no room next to FM's numbers; make the
window wider. "FM's numbers differ": what FM shows doesn't match the player NFHub read, so nothing is painted to be
safe. Click PA again to turn the numbers off, or set `PaTileClick = Popup` for the old pop-up.
</details>

<details>
<summary><b>No player photos in NFHub</b></summary>

NFHub looks for face packs in FM's graphics folder: `Documents\Sports Interactive\Football Manager 27\graphics`, or
the user folder of your last save if you moved it. If your pack is somewhere else, set `FacepackFolder` to its
folder. A player whose id has no picture in your pack has no photo in FM either. Newgens are the exception: FM
draws their face, and NFHub shows it too (`FmFaces`).

A newgen still shows only initials? The lines with `FM face:` in the log say why (see the logs below).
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
