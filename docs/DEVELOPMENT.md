# NFHub for FM27: developer notes

How the mod reads the game, how each feature works, and what was checked. For players, see the [README](../README.md).

BepInEx 6 (IL2CPP) plugin for Football Manager 27 that shows players' true
**Current Ability** and **Potential Ability**.

- **Player profile:** CA / PA tiles in the header (next to the ability stars when
  Jonukas Skin Enhanced is installed).
- **Click PA** (or press **Ctrl+F6**): projected attributes at PA. This is an estimate,
  because FM doesn't store future attributes. From age 28 it projects no growth (see "Growth stops at 28" under
  NFHub). Since 1.0.0 the click (config `PaTileClick = Panel`, the default) writes the projected value after each
  number in FM's own attribute panel, on and off ("Projected attributes in FM's own panel" under NFHub);
  `PaTileClick = Popup` opens the pop-up of before, which also lists hidden attributes.
- **Player tables:** where the table has FM's *Ability* and *Potential* columns (e.g. the
  Player Database), the true CA and PA are shown there, replacing the star estimate, and
  those headers get a gold CA / PA tag. A table with an *Ability* column but no *Potential* column (the
  National Shortlist, 0.10.18) shows "CA / PA" side by side in the Ability column (each number in its
  tier colour, 15 px, 13 or 11 px when the column is too narrow for "152 / 171" - by column width only,
  re-checked every pass so a resized column follows; header tag "CA/PA" when it fits; sorting by
  Ability orders by true CA). Other tables (squad, some scouting lists) show
  "CA / PA" at the right of the Position cell. Config `UseAbilityColumns = false` always
  uses the Position cell instead.
- **Sorting:** clicking those Ability (CA) / Potential (PA) headers orders the rows by the
  true values, in FM's chosen direction. The mod rewrites the list view's row order
  (`StreamedListView.Indices`), keeping the selected player selected. Only the rows FM lists
  are sorted. When a search finds more than 10,000 players FM shows just its first 10,000,
  so use NFHub for a true top list over everyone. Config `SortByTrueValues = false` leaves sorting to FM. Since 1.0.1
  the sort reads each row's CA / PA live from memory at that moment (20 ms at most, then the list's numbers), so the
  order matches the cells although the list is read only on a save load, in a new in-game month or with Read again;
  players not in the list go last.

## Install

1. Get the latest release from the [Releases page](https://github.com/Nasseralenezd/NFHub-FM27/releases/latest).
2. No BepInEx yet? Unzip `BepInEx-6-be791-for-FM27.zip` into the FM27 game folder (next to `fm.exe`).
3. Unzip `FM27CAPA-<version>.zip` into the game folder too: it puts the mod at `BepInEx\plugins\FM27CAPA\FM27CAPA.dll`.
4. Start FM (the first start with BepInEx takes a few minutes longer). `README - FM27CAPA.txt` in the zip explains the rest.

Made on FM27 27.1.1; 1.0.0 is for FM's update of 15 December 2026 (Steam, Windows). The mod only reads the game; it never changes a save.

**Updates (0.10.9, `src/Updater.cs`).** When FM starts, the mod reads this repo's latest release from its release page (`/releases/latest` redirects to the tag; 0.10.11: not GitHub's API, whose 60 requests an hour per connection ran out)
(config `[Update] CheckForUpdates`; NFHub's refresh button asks at any time). A newer `FM27CAPA.dll` is downloaded,
checked (the SHA-256 in the release's `FM27CAPA.dll.sha256`, size, assembly name) and put in place: Windows lets the loaded DLL be renamed but not
overwritten, so it becomes `FM27CAPA.dll.old` (deleted at the next start) and the new file takes its name. A note at the
top right of FM's screen, a gold dot on the NFHUB tab and a line in NFHub say "restart the game to install it".
Since 1.0.0 the top-right note is hidden while NFHub is open; NFHub's line says it.
A release needs the assets `FM27CAPA.dll` and `FM27CAPA.dll.sha256` (`<sha256>  FM27CAPA.dll`) and a tag `v<version>` higher than `Plugin.VERSION`.

## How it reads the values

FM27's UI only exposes CA/PA to the paid In-Game Editor, so the plugin reads them from
the game's own player records in memory. Reads only, using `ReadProcessMemory` on the
game's own process, so a bad address can't crash the game. Nothing is ever written.

Layout around a player's person object P (FM27, Nov 2026 build). The person table holds
P, and the player data sits directly *before* it:

| Offset | Type | Meaning |
|---|---|---|
| P−0x138 | 15 × byte | position ratings 1–20 |
| P−0x129 | 54 × byte | attributes 1–100, displayed = (raw+2)/5 |
| P−0x024 | int16 | Current Ability |
| P−0x022 | int16 | Potential Ability |
| P−0x013 | byte | perceived PA |
| P+0x008 | int32 | internal index (= the game's `Index`; *not* always the slot in the person table) |
| P+0x00C, +0x010 | int32 | unique ID (= the game's `UniqueId`). **0.10.14:** people FM creates during a game (youth intakes) have 0 at +0x010; 0.10.13 and before skipped them (14,246 in a test save in Apr 2027, checked read-only on the live game: 87,063 players read, 101,309 with the fix). **0.10.25:** some people FM made itself have a number of 2,100,000,000 or more at +0x010 instead (6,349 newgens in a friend's Dec 2027 save, Max Dowman among them); they count too. FM's `UniqueId` is the +0x00C one (Mateo Mora: 2002044989, +0x010 2100053689) |

Verified live against the game's screens for Donnarumma (168/170), Yarmoliuk (147/165)
and Olise (185/190).

**"Player + staff" people (0.10.25, `src/MemClasses.cs`).** FM keeps an older player who also has a staff side as an
object of another class: `ACTUAL_PLAYER_AND_NON_PLAYER` instead of `ACTUAL_PLAYER`. These are players planning a
coaching career. A friend's Dec 2027 save had 10,184 of them, mostly born 1988-1997: Eric Dier, Messi, Xhaka,
Laporte, Stones, De Gea and others.

Before 0.10.25 NFHub knew one player type only, so these people were in no list. In that save the list missed 16,531
players in all: these, plus the second-id people above. Found and fixed read-only on 13 Dec 2026, FM27 27.2.0.

How their objects are laid out:
- The person part (P+0x08 .. P+0xA8) is the same as a player's.
- The player part is the same data, 0xF8 further down: positions at P−0x230, attributes at P−0x221, CA/PA at
  P−0x11C/−0x11A, the team at P−0x250 and the form record at P−0x278.
- Their staff side sits where a staff member's does (P−0x100..P).
- Checked on all 10,184 objects: 10,182 read as players and contracts point back to P (7,491 of 7,491).
- Dier's and Mateo Mora's 24 profile attributes equal FM's screen.

The distance isn't a constant. It comes from FM's C++ run-time type information:
- The type pointer at P+0 is a vtable. Entry −1 of it is a complete object locator, whose +4 field says where the
  person part sits in the whole object.
- `ACTUAL_PLAYER` has its person part at +0x288. `ACTUAL_PLAYER_AND_NON_PLAYER` has `ACTUAL_PLAYER` at +0 and its
  person part at +0x380.
- Any class built on the player type this way counts.
- `VIRTUAL_PLAYER` (placeholders born 1900) and `RETIRED_PERSON_*` aren't built on it, so they don't count.

Table discovery still learns the player type from a plain player only. Read the old way, no "player + staff"
object passes as a player (0 of 10,182), so it can't take their type for the player type.
**Staff type (1.0.0, `MemIndex.BuildStaff`).** Staff are the people of one object type. The table pass collects,
per type, every non-player record that passes `ParseStaff` (CA / PA 1-200, a birth date, staff attributes in range);
BuildStaff then picks:
1. the type whose RTTI class (`ClassOf` + `Pretty`) is `ACTUAL_NON_PLAYER`, FM's staff class, with 20+ records and
   4 of 5 of the first 50 named;
2. else the old rule: the type with the most records (1,000+, 40 of the first 50 named), skipping
   `NotStaffClasses` (`ACTUAL_PERSON_BASE`, `RETIRED_PERSON_NAME_*`, `VIRTUAL_PLAYER`, `AGENT`, `JOURNALIST`,
   `OFFICIAL`, `SUPPORT_STAFF` - not built on ACTUAL_NON_PLAYER, its person part 0x88 into the object, staff
   0x100); a type whose class can't be read still counts. The log says why step 1 failed (no such type, under 20
   records, or too few named).

Why: on the user's Leeds save (14 Dec 2026, only the English Premier League loaded) FM keeps light
`ACTUAL_PERSON_BASE` records for the people of the nations not loaded: 102,111 objects, about 32,700 passing
ParseStaff, against 19,597 `ACTUAL_NON_PLAYER` staff. The old rule (biggest type only) took those strangers as the
staff list, so no staff member on FM's screens was found (FM's staff screens kept words, the STAFF tab, staff tiles,
job-rating scale and hover card were wrong or empty). Other classes in that Leeds probe (objects, not ParseStaff
passes): `HUMAN_NON_PLAYER` 4 (human managers, built on ACTUAL_NON_PLAYER, own layout, fail ParseStaff - in no list,
as before), `SUPPORT_STAFF` 2,464, `OFFICIAL` 1,846, `JOURNALIST` 602, `AGENT` 594, `ACTUAL_PLAYER_AND_NON_PLAYER`
161 (read as players). On a full-database save (read-only probe, 14 Dec, 247,808 slots) `ACTUAL_NON_PLAYER` is the
ONLY type with records passing ParseStaff (62,122, 50 of the first 50 named; no ACTUAL_PERSON_BASE there; 0 of 5,156
SUPPORT_STAFF, 37,340 RETIRED_PERSON_NAME_STRINGS, 3,974 OFFICIAL pass), so both rules pick the same type. capa.log: "mem: staff type ACTUAL_NON_PLAYER (n staff
records), picked by FM's class name; other staff-like types: ACTUAL_PERSON_BASE n, …" (or "not recognised" with
the counts).

The person table is on the heap, so it's found once per session by a background scan
(about 2 s). Slot ≠ index in general: when people are removed FM closes the gaps (later
entries shift by 1, 2…) and a few entries sit out of order. So after the scan, one pass over
the table's whole memory region maps every player's index and unique ID to its object
(objects don't move); lookups use that map. In the Nov 2026 test save this gives 99,339
players. Since 0.9.11 the pass runs once per loaded save (and again only if FM moves the table); config
`RereadListMinutes` > 0 brings back a periodic re-read (it used to be every 10 minutes, and on opening NFHub
with an index older than 5 minutes), for new youth players and attribute changes during the save. If players stop resolving (new save), the plugin
scans again.
**Self-check:** the attributes read from memory are compared with the ones the game
displays on the open profile. If they disagree, the memory reader switches itself off
("–" everywhere, explained in the log) rather than show wrong numbers. This matters after
a game patch, which may move these offsets.

## Build and install

```
bash build.sh                  # needs VS 2022 Build Tools (Roslyn); compiles against the game's .NET 6
powershell -File install.ps1   # waits for FM to close, then copies into BepInEx\plugins\FM27CAPA
OUT=obj/test.dll bash build.sh # builds elsewhere: install.ps1 copies whatever is in bin\ when FM closes
```

Log: `BepInEx\plugins\FM27CAPA\diag\capa.log`. Ctrl+F7 logs the open player's values,
Ctrl+F8 dumps the UI tree. Config: `BepInEx\config\local.fm27.capa.cfg`.

## NFHub (player and staff search)

A **NFHUB** tab after the last tab in the top bar (CLUB; NATION in a national-team save, 0.10.18: FM shows
another tab group there, so `HubTab.TabGroup` takes the first shown `.buttongroup` under `#MenuBar`, whatever
its name, and logs where it went) opens a Genie-Scout-style search over every
player in the database (true CA/PA, ages from dates of birth in memory, names from memory).

**Look (0.10.0, `src/Theme.cs`).** Config `[Look] HubLook`:
- **Skin** (default) fits Jonukas Skin Enhanced, Dark Paper:
  - paper sheets on the desk, cream ink and FM-blue accents, square corners
  - PLAYERS / STAFF / CLUB / LIST and ROWS as the skin's underlined tabs, FILTERS and Done as FM's blue button
  - active filters as blue felt-tip chips, and the main presets next to them on the main screen (`TopPresets`: 8 for
    players, 4 for staff)
  - 28px rows with a rule under each; CA / PA in the skin's number font with a 3px bar (value out of 200,
    in the number's colour)
  - a blue mark on the row opened last, and a colour key under the list
- **Where the skin parts come from.** NFHub's elements carry FM's own classes, so the active skin paints them:
  - the paper picture comes from `layout-block-base-container`, the desk from `base-layer-content`
  - fonts come from `body-md`, `body-md-strong` (FM's table name cells), `table-header-xs` (its column headers) and `thematic-md`
  - flat paper and desk colours sit underneath in case a skin paints nothing
- **CA / PA colours (0.10.1)** are NFHub's tiers, the same as the CA / PA badge on FM's player profile: gold 170+,
  green 150+, light green 130+, yellow 110+, orange 90+, red under 90. 0.10.0 used the user's FM attribute
  colours (CA/PA ÷ 10) and they read badly on the paper: 150-159 in dark red (#920000, about 1.3 : 1 on the paper)
  and a red PA column. `[Look] CaPaColours = Attributes` brings them back. The 0.10.0 key `HubAbilityColours`
  is removed from the config file at start; if it is still there, it does nothing.
- **Attribute colours.** Attribute numbers (player and staff detail, staff job ratings) use the user's FM
  attribute colours, read at start from the colour profile of Jonukas Skin Enhanced
  (`BepInEx\heft-plugin\farben\<.aktiv>.txt`): 16+ red, 15 dark red, 10+ yellow, 7+ white, lower grey. A colour
  under 3 : 1 against the paper is mixed with the skin's cream until it reads (15 becomes brick red #BC625D);
  the log's "NFHub look" line names what was lifted. The detail pitch uses the profile's position colours.
- **Symbols.** The skin's fonts (Figtree / Barlow) have no ≤ ≥ ✕ → ≈ ▸ ▾ ▼ ▲, and FM draws nothing for a
  missing glyph (0.10.0 showed "Age ≤ 21" as "Age 21"). In Skin, `Th.G` swaps them: ≤ "up to", "Contract ends
  within", ✕ ×, → ›, ≈ ~, the tree's ▸ / ▾ as + / −. The column headers' sort arrow is a label of its own in
  the body font: ↓ / ↑. Classic keeps the old symbols (FM's own font has them).
- **Page buttons (0.10.6).** The ‹ › glyphs sat small, low and left of centre in 34 × 30 boxes, taller than the
  bar's other buttons. In Skin they are squares as tall as **× Close** (read once laid out; 24px until then) with
  the chevron of FM's own Back / Forward buttons (`ui-concepts-chevron-left_small` / `-right_small`, 16px) in the
  ink, centred. If FM's sheet does not paint that icon, the glyph comes back, centred. The log says which, once:
  "NFHub page arrows: FM's chevron icons, 24px squares (× Close is 24px tall)". Classic keeps the old buttons.
- **Scroll bars (0.10.2).** In 0.10.1 NFHub's bars were Unity's light grey defaults. In Skin, the parts of NFHub's 7
  scroll views get the classes of the same parts of FM's own SIScrollView (`siscrollview--vertical-scroller`,
  `--slider`, `--tracker`, `--dragger`, the repeat buttons...), so FM's style sheet can draw them as FM's own: a 7px
  track, a 4px thumb, no arrow buttons (seen in FM's UI dumps).
  - The first time a bar is shown, `Th.ScrollTick` checks it. If FM's sheet did not draw it (wider than 9px, arrow
    buttons, or no thumb to see), NFHub takes those classes off again and draws the same look itself (`Th.Flat`).
  - The log says which: "NFHub scroll bars: drawn by FM's style sheet" or "drawn by NFHub (...)".
  - Classic keeps Unity's default bars.
- **Light paper (0.10.3).** Jonukas' light looks (Paper, Paper Enhanced) paint NFHub's sheets light, and 0.10.2's
  cream ink could not be read there. Once FM's screen is up (the first add-on colour, or NFHub's first open),
  `Th.SensePaper` reads the colour the skin gives FM's own text (`global-text-primary` / `-secondary`, 70-160 labels
  on FM's screens). Dark text on most of them = light paper:
  - ink: FM's own text colours (Paper Enhanced: #292720, #504B3F), dark lines and faint dark fills in place of cream
  - FM's blue (#0D69A5) for links, the sort arrow and the FILTERS / Done buttons (white text); a light blue felt-tip
    for chips and the NFHub mark
  - CA / PA tiers in darker shades: 170+ #9E6400, 150+ #1B8746, 130+ #4E820C, 110+ #7D7700, 90+ #C2500F, under 90
    #B8322A; the default attribute colours as 16+ #E00000, 15 #920000, 10+ #85700F, 7+ the ink, lower #6E6A62
    (other profiles: greys to the ink or the soft grey, colours darker until 3.3 : 1). Each is 3 : 1 or more on the
    paper (#E3DFD7), the header strips and the marked row, and far apart from the others (worked out by script).
  - fewer than 12 labels to look at: the look named in Jonukas' own log (`BepInEx\jonukas-enhanced-diagnose.log`,
    "START  Skin: ..."), else dark. `[Look] SkinPalette = Dark / Light` forces one (default `Auto`).
  - the log says what it chose, once: "Paper: light (FM's text is dark on N of M labels; Jonukas look: ...)", and
    when NFHub (Skin) first opens "NFHub palette: light paper (...)".
  - Dark Paper is value for value as in 0.10.2.
- **The add-ons on FM's own screens follow the paper too (0.10.4)**, in every NFHub look (the user asked: "Yes,
  follow it"). On dark paper they keep their 0.9.22 colours, value for value. On light paper `Th.Fm` / `Th.FmTier` /
  `Th.FmAttr` give them the same darker colours as NFHub's light palette:
  - CA / PA badge on the player profile: tier colours in the darker shades, faint dark tiles, FM's soft ink for
    the captions; the NFHUB buttons (player and staff profile) in a darker gold (#9E6400)
  - role numbers in FM's role table (dark gold, youth grey #6E6A62), NFHub's blue role list on FM's card in FM's
    blue (#0D69A5), CA / PA in FM's tables, the staff job numbers
  - pitch numbers: the bright dots keep their colours, the ring around the selected / best one turns dark; the
    player card's own pitch becomes a light pitch (#D3CEC2) with dark lines
  - the projected-attributes card: the skin's lighter paper (#EFEEEB) with dark text
  - the line under the NFHUB tab in the top bar goes by the bar itself (FM's CLUB tab text): dark text = a darker gold.
- **Classic** is the look of 0.9.22, value for value.
- **When it applies.** The look is chosen when FM starts (NFHub builds its screen once). The **Look** button in the
  top bar switches the setting for the next start. A copy of 0.9.22 (code and DLL) is in `classic\`.
- **Log.** A moment after the first open, the log has a "NFHub look check" line: how many sheets the skin
  painted, whether it painted the desk, and which fonts the labels got.

- **Top bar:** PLAYERS / STAFF / CLUB, a name box (accents ignored), **FILTERS**, the match count and
  paging. Active filters show under it as chips; ✕ on a chip removes that filter, and "Clear
  all" removes every one. **CLUB** (0.9.12, `src/HubClub.cs`) lists the players of the club you
  manage (found from your team, the same answer the role ratings use): everyone who plays there,
  players loaned in included, plus the club's own players out on loan (their contract club, read
  from the contract at P+0xA8). It has filters and a sort of its own; its nationality tree offers
  nations only, and "Free agents only" is hidden there. A preset you click stays gold while the
  filters are still the ones it set.
  - **NATION** (0.10.19): when the manager's team is no club's first team (a national team: Norway, team 660), FM is
    asked for the team's nation (`IsNation`, `Nation`, `Nation.Name`, `Name` on the team reference; a nation
    reference's DatabaseReferenceField = 0x0A000000 + NationInfo.Id, checked against FM's name, else one exact name
    match). The button then reads NATION and lists every player whose first nationality (P+0x68) is that nation,
    wherever he plays; leagues / clubs in the tree, MEN / WOMEN and free agents work there as in PLAYERS (a nation
    pick other than the managed one gives 0). Dual nationals with another first nationality aren't listed (the
    second nationality isn't read). Club saves never ask. capa.log "NFHub nation:". The status is worked out on
    every tick, so a re-ask (reopen, a player detail) no longer leaves "Finding the club you manage…" for good.
  - Since 0.10.20 the manager's job (club or nation) is looked up as soon as NFHub opens, in any mode, until it is known
    (once per save), so the button reads NATION before its first click. Outside CLUB it only repaints the button, the
    tree and the status (the list shown isn't re-queried) and tries once per open; a CLUB click keeps its own 5 retries
    (`_clubRetries`, `_noJob` "no job" verdict after them). 1.0.1: a club or nation known from earlier stays listed
    when FM gives no team any more, but the status line says so ("NFHub couldn't find the team you manage (no job?) -
    still showing <club>"). The lookup's FM requests are released once it is answered.
    Since 1.0.0, while Too good for club is on in PLAYERS, the lookup outside CLUB also runs once per NFHub open
    when the job is already known: ClubTick counts it as over only once it has taken in this open's answer (`_jobTv`,
    compared by reference, so it holds when a player page's TeamTick answered first). In a dual-job save (a club and
    a national team) `_myClub` / `_myNation` therefore follow the context FM is in when NFHub opens (built 14 Dec,
    not yet run in game), and a new club or nation re-runs the list through Tick's Too good key check (the lookup
    itself still only repaints outside CLUB). Cost: the usual 3 FM requests per open (plus the nation's 4 when the
    team changed), and once per open the line "NFHub roles: the manager's team from …" (in a national context with
    the same team also "NFHub nation: … kept"). Since 1.0.1 the same once-per-open lookup also runs while a role is
    picked in PLAYERS (the role list's ≈ numbers need the team he has now). With neither on, or in STAFF, nothing
    changes: once per save, as before.
  - The profile's NFHUB button leaves CLUB / NATION for a player who isn't in that list (and for a name search).
- **Tabs (0.10.20**, `src/HubTabs.cs`; the user: "+" opens a new tab, a click switches, "×" closes). A row between the
  top sheet and the list, right above the column titles and above a player / staff page (it can't sit in the results
  sheet: a detail page hides that). Up to 8 tabs; × goes when one is left, **+ New tab** at 8. Each tab keeps its own
  mode, the filters of all three modes, the sorts, MEN / WOMEN / ALL, the filter screen's FIND text and whether it was
  open, its place in the list and the page open in it. The name is automatic: the person on the open page, else the
  preset it still is, else the mode and its filters ("Players: Age up to 21, PA 160+"), else the mode; cut at 26
  characters. A new tab starts as a plain PLAYERS list (`new Filters()`, staff `AgeMax = 90`, PA / CA / CA sorts) on
  MEN (WOMEN in a save whose players are all women; a tab made before the list is read waits as `NewTabWaits` and is
  decided once it is). The first tab of a game start takes `HubGender`.
  - **How.** The live statics are always the shown tab; the others are snapshots holding no FM requests (people by
    Index, Uid compared only when both are non-zero: FM-made youth read 0). A switch saves the shown tab, closes its page
    and requests (rows, board, VALUE asks; answers stay cached for every tab), puts the other's state straight into
    the statics (not through SetMode / SetGender / SetPageSize, which go to page 1 or write the config), repaints in the
    same click (the name-box poll would copy one tab's name into the other), queries through the 0.10.17 keep-place path
    (`_closed*` + `PlaceOnOpen`; a ROWS change meanwhile keeps the same first row), then shows the tab's page again
    (`MemReader.ByIndex` / `StaffByIndex`, and the pitch dot picked in it). A page no longer found leaves the tab on
    its list. Since 1.0.1 the place follows the player opened last only when his row was in view (or his page open) as
    the list was left; otherwise the scroll position is kept.
  - **NFHub closed and opened:** Close saves the shown tab the same way, so the next open comes back on its page (before
    0.10.20 every open showed the results). Another save: every tab forgets its page, place and marked row; its filters
    stay, but since 1.0.0 their club / league / nation picks are found again by name in the new save, and with
    HubKeepTabs the new save's own tabs take their place (none saved: one plain tab; tabs opened or changed after the
    switch are kept with them). See "Saved files" below.
  - **FM's NFHUB button** (player / staff profile): a tab already on that person (Index, Uid as a check) comes to the
    front: the shown tab if it is one, else the one left last (`ViewTab.Used`), never on a filter screen left open there.
    Else the person gets a new tab, so the shown list stays. The shown tab takes him when it has nothing to lose (no page
    open, no filter, and the matching mode: PLAYERS for a player, STAFF for staff; never a CLUB / NATION list) or when
    all 8 are in use.
  - Not kept: the scroll inside a player / staff page (one scroll view each, shared). Since 1.0.0 tabs come back after
    an FM restart, one set per save (see "Saved files" below). A VALUE
    sort still goes back to page 1 when FM's last values come in (as before tabs).
  - capa.log "NFHub view tab:" (switch, new, close; since 1.0.0 also the saved tabs: brought back, merged, saved,
    waiting pages), and "NFHub view tab N: M matches" for the tab's query.
- **Status line:** how many players (or staff) are in the database, and the in-game date NFHub uses for ages,
  growth up to 28, contract dates and staff job re-asks (`GameDate.Today`). The date is FM's own top-bar date when
  NFHub can read it, shown as it is ("in-game date 22 Aug 2026", since 0.10.5); until then an estimate from players'
  ages and dates of birth, shown with ≈ (~ in Skin). 0.10.4 and before showed ≈ for both.
  - Day or month first (0.10.19): '9/24/2026' (month first) and '24/9/2026' (day first) are both FM; on days 1-12 of a
    month ('5/10/2026') the order can't be read off the date. NFHub learns it from a day after the 12th or from FM's
    weekday next to the date (#WeekDay 'SAT', English only: the one reading on that weekday), and keeps it in the config
    (Diagnostics.DateOrder). Within a launch a learned order reads such dates exactly. After the next start the kept
    order gives only an estimate (≈) until FM confirms it again, because FM's language or date format may have changed;
    players' ages that rule its reading out win. Before this, such a date gave no date at all, and the AGE column showed
    birth years ("b.1998") until FM had shown a few players. capa.log "in-game date".
  - An exact date only lasts while FM's top bar shows the same text. When FM moves on to a date that can't be read
    exactly (5/5 was exact, then 5/6 with no order learned yet), it becomes an estimate (≈). FM's date never goes back
    within a save, so the last exact date is a floor: a reading before it is out, the one nearest after it is the
    estimate when no kept order decides, and Today never falls below it (nor below the ages' lower bound). A save load
    (`ResetSession`) clears it.
  - Only FM's own date element once it has shown a date (0.10.23). Screens without it (a match, its team
    selection) show other dates, such as the next fixture's. '6/18/2027' and '6/30/2027' were taken as FM's date on
    11 Dec 2026 while FM was on 3/27 and 6/11, the first for 36 minutes. Once #Month has shown a date in this launch,
    any other text's date is ignored and the date stays as it was ("in-game date: '…' on screen ignored", first 10).
    Other texts in the top bar, or the whole screen, still count with a skin that has no #Month date.
- **The big filter screen** (FILTERS) opens over the list, which keeps updating behind it. Its
  **FIND** box narrows the whole screen as you type: "pace" finds the attribute, "fra" finds
  France, "dc" the centre-back chip, "wonder" the preset. Esc or Done closes it. Since 0.10.20 it opens over a player /
  staff page too, instead of closing it (`DoneFilterPanel`): closed by the user (Done, FILTERS, Esc) with the mode, MEN /
  WOMEN / ALL and filters as they were when it opened (`PanelSig`, kept per tab, the name box read after taking its focus
  off), the page is back; anything changed, the new list shows. Since 1.0.1 a click in the head (a preset, also the
  lit one, a chip's ×, Clear all, MEN / WOMEN / ALL) or a changed name closes the page and Compare in the same way
  (`ShowNewList`; a page still waiting for the list is dropped, `DropHeldPage`). While FILTERS is open, `PanelSig`
  still decides. The top bar's page arrows and ROWS do nothing while a page, Compare or FILTERS covers the list, and are
  dimmed then (`ListCovered`, `PaintPager`; a page's own ‹ › are others). A tab switch, NFHub's Close and FM's NFHUB button only
  hide it (`CloseFilterPanel`). It has four columns:
  - **Basics:** age, CA and PA ranges; growth (PA−CA) minimum (players 28+ count as 0); preferred
    foot (left, right, or either = both feet 15+, as the player detail says); **FM underrates** (true
    PA minus the PA FM's scouts believe, at least N; players under 28 only); presets (Wonderkids =
    age ≤ 21 and true PA 160+, Young newgens, New youth, Hidden gems, Best now, Too good for club, FM underrates,
    Two-footed, Contract ending, Transfer listed, Loan listed, Pro youngsters, Reliable, Risers, Fallers, Young risers,
    Fading veterans, Reset); since 0.9.6 also **Free agents only**
    and **Contract ends within** (CLUB · CONTRACT), since 1.0.0 **Too good for club** (below), **CA change** and
    **New youth** (see Risers and fallers, Intake radar) and **MY PRESETS**, the
    user's own (see "Saved files" below); since 0.9.22 **PERSONALITY** (below). The
    column scrolls when the screen is short.
    - **Layout (1.0.0, `src/HubBasics.cs`, the user's pick "B - New style").** Five section sheets in one scroll:
      AGE · ABILITY (every mode), CA CHANGE · YOUTH (CA change with Read again; Newgens only beside New youth),
      CLUB · CONTRACT, PERSONALITY (these three in PLAYERS and CLUB only) and PRESETS (built-in, then MY PRESETS).
      While a sheet has filters on in the shown mode, its header shows "N active" and a Clear. That Clear resets only
      the sheet's own filters (a CHANGE sort goes back). Every filter, FIND key, mode rule and note updater is the one
      from before; only the layout and the look changed. FIND hides a whole sheet when none of its rows match. The
      column is 388 px wide (350 before). capa.log "NFHub filters layout (<mode>)" says once per mode whether the
      columns fit the screen. The rows:
      - compact steppers (a 116 px label column, an 84 px − number + well)
      - joined bars for the CA / PA quick minimums and the one-of-a-few choices (Preferred foot, CA change, Contract
        ends within)
      - tick rows with a one-line hint
      - a "?" at a row's right that opens its long note under the row (one at a time, all closed when FILTERS opens);
        warnings stay on screen
  - **Positions:** a pitch of the 15 positions; a player matches if he can play any picked one.
    The rating needed is selectable: natural 18+, accomplished 15+ or any 10+.
  - **Nationality · League · Club** (0.9.6, one tree; it replaced the nation and club lists). At
    every level the name filters and the ▸ arrow opens the next level:
    - a nation's name = players of that nationality (most players first, with the count); its ▸ =
      the leagues its country plays in this save, strongest first (England: Premier League, EFL
      Championship, EFL League One in the test save);
    - a league's name = every player at its clubs; its ▸ = its clubs, strongest first;
    - a club's name = that club.

    Picks combine like this: nations AND (any picked league OR any picked club). FIND narrows the
    tree to the matching nations, leagues and clubs (60 strongest clubs that match). Staff: nations
    only. "Leagues this save plays" = this season's start within 400 days before / 200 after the
    in-game date (208 of 935 leagues in the test save); the others keep 1900 or the database's old
    dates. Clubs outside those leagues are found with FIND. The data is read from memory for all
    clubs at once; the layout is under LeagueInfo in `MemIndex.cs` (team +0x28 type, +0x30 club,
    +0x50 league; league names +0x40/+0x48/+0x50, country +0x60, season start +0x148; club country
    +0xD8).
  - **Attributes:** up to 6 minimums on FM's 1–20 scale, added from a catalogue of all 54
    attributes, grouped Technical / Mental / Physical / Goalkeeping / Hidden / Feet, plus (0.9.22) the 8
    hidden personality values as group **Personality** (Adaptability, Ambition, Loyalty, Pressure,
    Professionalism, Sportsmanship, Temperament, Controversy; already 1–20 in memory, no conversion).
    Injury Proneness, Dirtiness and Controversy are maximums, since lower is better. A player whose
    personality values couldn't be read fails a personality slot.
- **MEN / WOMEN / ALL (0.10.8**; the user: "search only male or female not both in same"). Tabs after PLAYERS /
  STAFF / CLUB, one choice for the player and staff searches (per tab since 0.10.20), Men by default, kept in config
  `HubGender` (the last one picked; a new tab starts on Men since 0.10.20). Hidden in
  CLUB (one club: all of one kind). The gender is bit 0x10 of the byte at person +0x19 (`MemReader.OffFemale`),
  found 8 Dec 2026 read-only on a live game: set for 9 of 9 women players and 5 of 5 women staff, clear for 10 men
  players and 3 men staff, the only bit splitting both. The filters' league / club tree follows it: a club is a
  women's club when most of its players are women (Barcelona's women's team is a club of its own in FM), a league
  when most of its clubs are. The list read logs "mem: gender ...: N women and M men players, ..."; every player /
  staff detail compares the bit with FM's `IsPersonFemale` ("NFHub gender check: k of n agree with FM").
- **Newgens (0.10.22**; the user picked "Newgens + the 2 fixes"). A newgen is a player FM made itself during the
  save. The mark is bit 0x08 of the byte at person +0x18 (`MemReader.OffNewgen`, `PlayerRecord.Newgen`,
  `PlayerInfo.Newgen`), found 11 Dec 2026 read-only on the user's Jun 2027 save:
  - FM's `Regenerated` said True for all 180 youth intake players asked and False for all 40 older players; the
    bit split them with no exception (a test build compared 1 KB of each player's person object).
  - Over all 94,003 players it was set for 21,927, every one with a unique id of 2,002,082,783 or more, and clear
    for all 72,075 database players, the 6,761 born 2009 or later among them.
  - It stays after a reload. The 0 at +0x10 (0.10.14) does not: FM writes the id there once the save is loaded
    again (`PlayerInfo.MadeThisSession`, kept for the check only).
  - The 5,093 flagged players FM made when the game started (person +0x95 = 1; the intake ones have 2) are
    newgens too: FM said True for 60 of 60 asked (11 Dec 2026, 170 of 170 agreeing in all), so the bit alone is
    the rule.
  - Shown as an N stamp after the name in the list (Skin legend explains it), NEWGEN on the player page (FM's
    answer wins there once it comes), NEWGEN after the CA number on FM's own player profile (the badge; the user:
    "in his FM profile dosent say anything" - FM never shows it), all in sky blue (the user's pick; Skin's Accent,
    Th.Fm's blue on light paper), the **Newgens only** switch (FILTERS, CA CHANGE · YOUTH; chip "Newgens"), the
    **Young newgens** preset (newgen, age ≤ 21, best PA first; also on the Skin main screen) and the newgen-only
    personality labels (FILTERS → PERSONALITY, group "Newgens only").
  - Check (`HubNewgen.cs`): once per save, while NFHub is open, FM is asked "Regenerated" about about 250
    players by group (game-start, intake, high-id database players, the youngest database players, older ones,
    people made in this session) the HubValues way. capa.log: "NFHub newgen check (run 1): N of M agree with FM's
    "Regenerated"", a line per group and every disagreement by name; only then
    diag/newgen_check_*.tsv with the person bytes. The player page logs "NFHub newgen check (page): k of n".
- Sort by clicking NAME, AGE, CA, PA, FM PA, +/- (PA−CA) or CONTRACT (first click: soonest first;
  free agents and contracts without an end date always last).
- **POSITION, CLUB, NATION, VALUE sort too (0.10.7**; the user: "i cant sort those fix"). Ties go by CA, best first.
  - POSITION: by the position the cell shows first (the best rating), goalkeepers first, then DR DC DL, wing-backs,
    DM, midfield, attacking midfield, ST last. CLUB and NATION: A–Z by the name shown (free agents / no nation last).
    All three come from memory: the whole list sorts at once.
  - VALUE (highest first): FM's value is not in memory, so NFHub asks FM for the value of every player in the list,
    100 at a time (src/HubValues.cs, the board check's way: callbacks only record, requests released from the tick,
    3 s timeout, one retry), then sorts once all are in. The status line counts it ("asking FM for values 40 / 62").
    Values are kept per player until the in-game date moves (the rows' own answers too). A list longer than 2,000
    asks about its 2,000 highest-PA players; they come first by value, the rest after them by CA ("by value: the
    2,000 highest PA first"). The order is FM's view: "No information from agent" players go last. Since 1.0.1 the
    order goes by the middle of FM's text only while every text reads for certain in English; once one doesn't
    (another language), by the numbers in FM's record for every player (`RecordMid`: SortValue = low × 1,000,000,000 +
    high, checked against TransferValueRangeMaxValue). Values of an earlier in-game date are dropped before the query,
    also after days with NFHub closed. The log says
    once per sort: "NFHub value sort: N players, K with a value from FM, ... asked in S s".
  - Staff mode: NATION sorts; JOB and CLUB come from FM row by row and BEST AT is not a sort, so those clicks do nothing.
- **Rows per page** (0.9.5): ROWS 20 / 50 / 100 / 200 in the top bar (config `HubRowsPerPage`,
  default 100). The rows sit in a scroll view (mouse wheel: 3 rows a step). FM is asked about a row's
  club and value (staff: job and club) only once the row is on screen or near it, so a long page
  costs FM no more requests than a short one. Changing the size keeps the first result shown on the
  page shown. The staff board check looks at the whole page plus 60 (at least 160). capa.log
  "NFHub list: viewport …" (0.9.6, first few times) shows the list's size on screen and which rows asked FM.
- **Listed for loan** (0.9.18, players and CLUB): a toggle in CLUB · CONTRACT and the preset **Loan listed**
  (best first) show only players their club has listed for loan. From memory: contract (P+0xA8) byte +0x57 holds
  FM's listing flags, 1 = transfer listed, 2 = listed for loan (both can be set; FM shows them as
  TransferStatusDetails / LoanStatusDetails). Checked 5 Dec 2026 against 200 player-search results and the
  Napoli squad (FM's "Listed" / "Not set"). For a loanee the flag is the parent club's. The list itself is read
  when a save loads, but this byte, the playing time (0.10.23) and the contract's end date (1.0.1) are read again
  (about 0.2 s, off the main thread) when NFHub opens and
  when the filter is switched on, at most once a minute (15 s for the toggle): capa.log "mem: listings read
  again". The player detail shows FM's own LOAN STATUS ("Listed") and logs "NFHub loan-list check: N of M agree". The
  main thread stores the new end dates (`MemReader.TakeListed`, from Pump), so the UI never sees half a date; a player
  whose contract is
  gone is marked `PlayerInfo.Released`, only on proof (`ContractGone`: his unique id still reads as his and the contract
  pointer is empty; a failed read or another one's record leaves everything as it was). He is a "Free agent" in the list
  until FM names a club, in Compare, in the CLUB sort and for Free agents only, never on loan, and left out by Too good
  for club. The log line ends with "N contract end dates changed (M released)"; right after a list read N must be 0. The contract club stays as old as the list.
  FM's loan status can also be "Unavailable" (not available for loan, set by FM for key players; Bobb, Berge,
  Helland, Ajer on 9 Dec 2026): no listing, contract bits clear. Since 0.10.19 the check maps the texts (Not… /
  Un… = not listed, …listed… = listed) and logs a text it doesn't know once without counting it.
- **Transfer listed** (0.9.22, players and CLUB): the same flag byte, bit 1 - a toggle next to Listed for loan in
  CLUB · CONTRACT and the preset **Transfer listed** (best first). Both toggles on = listed both ways. Free
  agents only switches both off. Re-read with the loan flag (capa.log "mem: listings read again … N transfer
  listed, M listed for loan"; "mem: index built" counts both too). The player detail shows FM's own TRANSFER
  STATUS (TransferStatusDetails.TransferStatusDescription.Text; the Napoli squad answered "Not set" for all 33
  on 5 Dec 2026) and logs "NFHub transfer-list check: N of M agree".
- **Out on loan** (0.10.17, players and CLUB): toggles under the listing buttons, **Out on loan** / **Hide
  players out on loan** (chips "Out on loan" / "No players out on loan"). A loanee's CLUB cell reads "Fiorentina
  (loan from Real Madrid)" and the player detail shows "on loan from Real Madrid" under the club; both only while
  FM's live club is still the memory one. On loan = the club he plays for (P-0x158 team's club) isn't the
  contract's club (P+0xA8 → +0x10 team's club) **and** neither is the other's reserve / B team. FM keeps many
  reserve sides as clubs of their own (Castilla, Real Madrid C, Barça Atlètic, Stuttgart II, Philadelphia II,
  Tacoma, Club NXT): a club object's vector at +0x30 (begin/end) lists its reserve clubs' first teams (Real
  Madrid: Castilla, Real Madrid C; Man City: none; at most 2 in the test save), read once per index into
  ClubInfo.Parent; both clubs are compared by their root (MemReader.ClubRoot). Test save, 9 Dec 2026: 9,114
  players away from their contract club, 2,932 of them at its own reserve club, about 6,180 real loans. Real
  loans to another club's B team stay loans (Bochum → Stuttgart II, Man City → Girona B), and Willem II is a
  club, not a reserve side: no name rules. In CLUB, Out on loan = the club's own players playing for another club family.
  capa.log "mem: reserve teams - N clubs are another club's reserve / B team …; of N players away from their
  contract club N are on loan, N play for its reserve team". The player detail asks FM four person properties
  and logs a tally for each: LoanClub.Name ("NFHub loan check", no value = not on loan) against OnLoan,
  IsAwayFromContractClub ("away-from-contract-club check") against Club != ContractClub, ContractClub.Name
  ("contract-club check"), and IsLoanIn. IsLoanIn gave not one answer on 9 Dec 2026 (10 players, Marmoush
  included): it seems to need a club context, and "no value" answers were dropped. Every path's first 8
  distinct (answer, memory state) pairs are logged raw as "NFHub loan answer <path>: …", "no value"
  included; the answers are only recorded in FM's callback and judged when the detail is left (FM may
  answer "no value" first), each player once per path; club names go through Clean() (link data).
- **Too good for club** (1.0.0, players; `src/HubTooGood.cs`): a switch in CLUB · CONTRACT under Free agents only
  (the two switch each other off), its chip, and the preset **Too good for club** (best CA first; on the Skin main
  screen too, after Best now). `Filters.TooGood` holds only the rule, never a club id or a CA: tabs keep their
  Filters across a save switch. Each query works out the reference once before the loop (`TooGoodPrepare`, with a
  table of every club's root club, its level and players built once per club list), and the check runs right after
  Free agents only.
  - **Rule A** (your club known, `_myClub`): CA ≥ your level, rounded, **and** his club's level < yours. A level is
    `ClubInfo.Strength`, the best 11 CA average of the players there (MemIndex); yours is your root club's
    (`MemReader.ClubRoot`; your own club's if the root has no ClubInfo). Chip "Too good for club (Leeds 131+)".
  - **Fallback** (no club known: a national-only save, no job, the national side of a dual job, or before the club
    is found / while FM can't make references yet): CA ≥ his club's level + 15. Chip "Too good for club (15+ over
    own club)". Never an empty "waits" list: the chip and the FILTERS note ("Now: …") say which rule is in use.
    The note is also set by Tick's 0.3 s check while FILTERS is open (`UpdateTooGoodNote`, in its own try; an
    unchanged text isn't set again), so it follows the club or nation NFHub has found (one found after FILTERS opened
    too) also with the switch off; a club found re-runs the list itself only through the key check below, while the
    switch is on. A dual job: while the switch is on, the job is asked again on every NFHub open (the 1.0.0 part of
    the job lookup under CLUB / NATION), so opening NFHub in the national team's context is enough for the fallback
    (chip "Too good for club (15+ over own club)", note "Now: you have no club: national team Norway - CA 15+ above
    his own club"), and the next open in the club's context goes back to rule A at the club's level (capa.log "NFHub
    club: the manager's team <id> -> <club> (…)"). A club or nation found then re-runs the list through Tick's key
    check.
  - **His club = the owner**, `ClubRoot(ContractClub ≥ 0 ? ContractClub : Club)`: a loanee is judged at the club
    that loaned him out, a B team player at the parent club - the club he would be bought from and the squad he has
    to get into, not where he is parked.
  - **Left out**, each counted: your own players (his club's root is yours, or he plays at your club or your B team:
    loaned in), free agents, an unknown club (no ClubInfo), clubs with under 11 listed players (`ClubInfo.Players`;
    a small database lists about 9 a club, so such a level is a few names, not a squad) and, under rule A, the other
    gender than your club (`ClubInfo.Female`) whatever MEN / WOMEN / ALL says - a WOMEN list with a men's club is
    empty and the chip and note say "your club is a men's club". The fallback follows MEN / WOMEN / ALL.
  - Hidden and not applied in CLUB (one club), like Free agents only: the switch, the chip and both copies of the
    preset (`PresetRow` puts them in `_notClub`). NATION applies it (the fallback: the nation's players too good for
    their clubs).
  - Tick re-runs the list when the reference changes (the rule, your root club, its level, the club list): outside
    CLUB nothing else re-runs it when `_myClub` arrives (with the switch on, a job change found by the once-per-open
    lookup re-runs it the same way). capa.log, one line per new reference (at most 30 a game session) with the
    tallies of the query that used it: "NFHub too good: rule A - your club Leeds United (club 394) level 131.4
    (best 11 CA); kept N of M with CA 131+; left out own A, free agents B, small clubs C (<11 players), other gender
    D, unknown club E, at a club as strong or stronger F" (rule A tallies only players at the CA bar or above), or
    "NFHub too good: rule: CA 15+ above his own club (you have no club: national team Norway); kept N of M; left out
    free agents B, small clubs C (<11 players), unknown club E, not 15+ above his club F". The counts are after the
    filters checked before it (in NATION its nation, gender, newgens, CA / PA, growth, CA change, FM underrates,
    nations, clubs / leagues, free agents); later filters (listings, loans, contract, age, positions, foot,
    attributes, personality, name, role, Similar) are not reflected.
  - Simulated on a 124,641-player dump (grouped by the club a player plays for: the dump has no contract club): a
    club of level 131 keeps about 260 players, 145 about 105, 160 about 27; the fallback about 320. 4,949 of 7,448
    clubs list under 11 players.
- **Number steppers** (0.10.18, every − n + in FILTERS): `Btn(..., repeat: true)` gives the button Unity's
  repeating `Clickable(action, 400, 80)` (one step on press, then every 80 ms after 400 ms while the pointer
  stays on it; it replaces the Button's own Clickable, so no `add_clicked`). Steps land on the step's grid
  (`StepTo`; every stepper now steps by 1 - CA / PA / Growth / FM underrates went from 5 to 1 on request -
  so the grid only matters if a step above 1 comes back). Buttons and typing share one path (`Use`:
  clamp, set, `_dirty`, the search pushed 0.25 s on, `after`), so a held button or typing searches once it
  stops; a value already in use changes nothing and asks for nothing. **Typing**: the number is a
  TextField named `nfhub-num` (max 3 characters, `NumBoxTick` every frame, no callbacks). A box that gets
  the focus is emptied (unless typing already began that frame) so typing replaces the number. Nothing
  counts while typing; the box is read when the edit ends (`CommitNumBox`: a whole number is used,
  clamped; empty or letters keep the old number; then the box shows the number in use):
  **Enter** - Unity's TextField ends the edit itself after every key of that frame and moves the focus
  from its inner text element to the field. NFHub sees that with the LEAF focus
  (`focusController.GetLeafFocusedElement()`; `focusedElement` is retargeted to the outermost composite
  root, so it names the TextField even while typing) in `FocusedNumBox(out onBox)`, counted only after
  typing focus was seen (`Editing`). Backup: the runner's Enter key, used two frames late (`_enterWait`; a key
  the runner sees in frame E can reach UI Toolkit only in frame E+1's dispatch, after the runner of E+1),
  when that frame's keys have reached the box - reading it in the same frame lost a digit typed with it,
  since the runner's Update runs before UI Toolkit's key dispatch; **Esc** - NFHub drops the
  edit (`CancelNumBoxEdit`; `NumBoxTick` runs before the Esc branch, so it acts on this frame's focus).
  Not always in that order (0.10.21): in game, 10 Dec, Unity's TextField took Esc BEFORE the runner saw the
  key, two of two tries - it put the old text back and ended the edit, `NumBoxTick` let go of the box, and
  Tick's Esc found no box, so it closed the filter screen too (over a page: the page as well, the filters
  having changed). `NumBoxTick(enter, esc)` now notes the frame an edit ends without NFHub
  (`_numEndedFrame`: Unity ended it, or the focus went off the box) and drops an edit that ends in the frame
  Esc is seen; `EscEndedNumBoxEdit` gives Esc to the box when that end was 0-2 frames ago. The log says which
  side saw the key first: "NFHub number box: Esc dropped the edit (NFHub saw the key first)" or
  "(FM's text box saw the key first, N frame(s) before NFHub)" - the game run of the fix logged the second one three
  of three times, at 0 frames. Since 1.0.1 the name box follows the same 0-2 frame rule: Esc while the caret is in it
  only leaves the box and keeps the text (`EscLeftNameBox`, after the save strip and before FILTERS). Why (Unity 6000.3 source, KeyboardTextEditor): Esc on KeyDown, while
  the inner text element has the focus, calls RestoreValueAndText (the text saved at focus-in, before NFHub
  empties the box) and MoveFocusToCompositeRoot (focus to the TextField: NumBoxTick's onBox branch). FM.UI uses
  the uGUI EventSystem path (InputSystemUIInputModule, PanelEventHandler.Update pops the key events during
  ScriptRunBehaviourUpdate), so UI Toolkit's key dispatch sits beside the runner's Update with no fixed order -
  the "runner first" above is not guaranteed; the Enter backup is only a fallback. Testing note: a key tap shorter than a frame
  (a test tool's ~10 ms tap) is missed by the runner's once-a-frame poll while Unity still gets it - hold the
  key ~0.1 s as a real press does;
  **leaving the box** (a click or Tab elsewhere, the filter screen closing); **any NFHub button**
  (`Btn` runs `FlushNumBox` before its action, so + after typing 15 gives 16 and a preset or Reset all
  isn't undone by a late commit); **Close** and **SetMode** flush too (no edit carried to the next open
  or another mode). Live use while typing (first try) was dropped after review: typing 1 then Backspace
  left CA max at 1, and retyping a number searched on its prefixes and reset the page. Known one-frame
  edge: Tab into a box and type, in the same frame, the one digit already in use - it is emptied.
  Refreshers and the buttons never rewrite a box being typed in. `UpdateTyping` counts a focused number
  box, so FM's shortcuts pause (digits, Enter). The first typed box logs "NFHub number box: typed …".
  The first held
  run logs "NFHub stepper: hold repeat works": a step counts as held when the button's `m_Repeater` is
  active (`FromRepeater`; Unity steps on the press before it starts the repeater and pauses it on
  release), so fast clicking by hand never logs it. A hold cut short by NFHub leaving FM's panel (a
  second Esc while holding, FM navigating) never gets its release: the Clickable stays pressed with its
  repeater armed and would step on mouse-over after a reopen. Every reopen pauses such a repeater and,
  only if the pause took, gives the button a fresh Clickable (`ResetRepeatButtons`, logged); the old
  Clickable without its button would throw in Unity's scheduler every frame if its repeater still ran.
  Under CA and PA, quick minimums **100+ … 180+**
  (`QuickMins`): set the minimum (the maximum goes to the top if it was lower), the lit one is the current
  minimum, clicking it again clears it - except within 0.8 s of leaving a box that just got that same
  number (`JustTyped`, 0.10.18): leaving puts it in use right before the button acts, so it stays on.
- **Personality** (0.9.22, players and CLUB): FILTERS → Basics → PERSONALITY, label chips in three groups
  (Driven · professional: Model Citizen, Model Professional, Professional, Perfectionist, Resolute, Driven,
  Determined, Iron Willed, Resilient; Leaders: Born Leader, Charismatic Leader, Leader; Others: the Fairly …
  labels, Spirited, Light-Hearted, Jovial, Very Ambitious, Ambitious, Very Loyal, Loyal, Honest, Sporting,
  Balanced). Pick one or more; a player matches if NFHub's label for him is one of them. The label is
  Personality.Label (the rule set the player detail uses) on the 8 values stored with each player when the list
  is built (person +0x70..+0x77 inside the record already read, no extra reads; PlayerInfo.Pers, 0 = not all
  1–20), Determination and Leadership from the record and the age (needs the in-game date; the age-23 rules
  count everyone as adult until it is known). The values are the ones at save load (the detail reads them
  fresh). Newgen-only labels (Slack, Casual, Temperamental, Mercenary, Fickle, Unambitious, Unsporting,
  Realist, Easily Discouraged, Low Determination, Spineless, Low Self-Belief) apply to newgens since 0.10.22
  (`PlayerInfo.Newgen`, see Newgens; before that every player got the database players' rules, as the unique
  id alone doesn't tell). Check: list rows ask FM for its own "Personality" (first 400 players
  where FM knows it, e.g. your own squad in the CLUB tab) and capa.log "NFHub label check (list): N of M
  agree" plus each mismatch with the values. Preset **Pro youngsters**: age ≤ 23, PA 140+, any label of the
  Driven · professional group, best PA first.
- **Reliable** preset (0.9.22): Consistency 15+, Important Matches 15+, Injury Proneness ≤ 8, CA 120+, best
  first - the hidden attributes in ATTRIBUTES (group Hidden), set in one click.
- **Contract** (0.9.5, players): CONTRACT column (month and year, amber within 12 months of the
  in-game date, "–" for free agents and contracts without an end date) and, in the filter screen's
  Basics column (CLUB · CONTRACT), **Contract ends within** any / 6 months / 1 year / 18 months / 2 years of
  the in-game date (free agents and contracts without an end date are left out; it waits for the
  in-game date like the age filter). Preset **Contract ending**: within 1 year, CA 120+, best first.
  From memory, for all players at once:
  - P+0xA8 points to the player's contract, which points back to him at +0x08. In the test save
    85,346 contracts = exactly the players with a club, 0 mismatches; free agents have none.
  - +0x48 = end date, int16 day of year + int16 year (the birth date's format); year 1900 = no end
    date (FM's "N/A", 10,779 players). +0x4C = date joined, +0x44 = date signed, +0x20 = weekly wage
    in the base currency, +0x10 = the contract club's team object.
  - For a loanee it is the parent club's contract (Marmoush: Man City until Jun 2029 while on loan
    at Tottenham, which the CLUB column shows): the date that decides when he can leave for free.
    9,114 players in the test save play away from their contract club: 2,932 at its own reserve club
    (Castilla, Stuttgart II: not loans, see Out on loan), about 6,180 on loan.
  - Matches FM's `FullContract.EndDateDescription` for Haaland, Foden, Messi, Yamal, Nico Paz,
    Ahanor and Ronaldinho. capa.log "NFHub contract check: N of M agree" compares every detail opened
    (FM's date in the user's own format; "N/A" = no end date).
  - Staff contracts are not read.
- **FM PA** (0.9.4, players): FM's own potential estimate (the perceived PA byte, P−0x13), dim
  next to the true PA. FM's wonderkid lists and scouts go by this. In the 0.9.4 test save FM rates
  many youngsters far above their true PA (Lewis-Skelly 200 vs 172, Marc Bernal 200 vs 161), so
  they rank lower in NFHub than in FM, or drop out of the Wonderkids preset (true PA 160+): 134
  players aged 21 or under have FM PA 180+ but true PA under 160. That is deliberate: they won't
  become wonderkids. To see FM's own view, sort by FM PA with no PA filter. Negative-range PAs
  from the database are already fixed per save; the index has every player object (99,339 of
  99,339 parsed).
- **Growth stops at 28** (0.9.4, players; `Model.GrowthEndAge`). FM's perceived PA equals the
  current ability for 99.9% of players aged 28+ in the test save (19.7% at 27, about 10% at 24):
  FM itself expects no more growth from 28. So for a player of 28 or more NFHub shows "–" in +/-,
  "none" in the growth tile and no arrows (in the detail and in the Click PA popup). The growth
  filter and sort count him as 0, and "FM underrates" leaves him out, because there FM's
  estimate is just his CA and true PA minus it would only repeat PA − CA. Example: Ronaldinho at
  46 (CA 71, PA 190) showed +119 and arrows to 19 before. Before the in-game date is known no age
  applies. Staff growth is unchanged: staff ability grows with experience at any age.
- Nationality comes from memory (see below), for the whole database. Club and value are asked from FM itself for the visible rows only, using a
  person reference built from `DatabaseReferenceField = 0x01000000 + Index` (enabled only
  after the rule held for real players, then name-checked once per loaded save).
- Esc, the Close button, the NFHUB tab or clicking any FM screen closes it.
  **FM moving to another screen (1.0.0, `FmNavigated`).** NFHub closes when a new screen panel shows in one of FM's
  screen layers (`FmWatchLayers`: #MenuBody, #ReportBody, #CardBody, ... - their direct `.panel` children, on screen and
  50 px or bigger; FM parks a hidden one at x -50000), or when a profile / tool it was opened over closes (`FmOverLayers`
  #ReportBody, #Report; not #CardBody / #Card, empty in every dump: gone or parked on 2 watch passes in a row, a fade
  alone doesn't count - FM's Back or the top-bar tab of the screen under it add no panel). The snapshot is taken at open
  and again for 0.75 s and at least 3 watch passes; the profiles watched ("the base": shown ones only) on the pass
  after, logged once per open and when it changes (30 a run): "NFHub watch: over PlayerReport (#ReportBody) - NFHub
  closes when FM closes it (FM's Back)". The base is dropped and taken again ("taken again after ..." in that line):
  - 0.9 s after an Esc NFHub used and stayed open for (a page back to the list, FILTERS, Compare, a number box, the
    own-preset save strip: `ReSettle`). FM gets the same key - its Esc is Navigation/CloseCardPC and Global/Cancel -
    and may close the profile under NFHub. The new-panel rule keeps running (an FM tab clicked then still closes it);
  - while FM's processing card or a loading screen is up and 0.6 s after (Continue, Save: FM may close a profile then).
  No profile counts as closed, and no base is taken, while no screen under it is there (FM minimized, a display change).
  Not covered: FM showing another person in the same panel element (not seen; unknown).
  Until FM's 9 Dec 2026 update FM marked shown panels `.panel--visible`
  and NFHub watched that class; the update dropped it (0 of the 10 UI dumps after it), so from then until 1.0.0 FM
  moving to another screen (a top-bar tab, Back) left NFHub open over it. FM's pop-up layers (a menu, the Save
  processing card, a Quit? dialog, a loading screen) don't close it.
- **Where NFHub sits (1.0.0, `PlaceRoot`).** FM's main UI document is a stack of layers, bottom to top: #Background,
  #MenuTitle (top bar), #MenuBody (a screen), #MenuBodyMatch, #Menu, #ReportBody / #Report (a profile), #CardBody / #Card,
  then the pop-up layers #Overlay, #Tooltip, #Ribbon, #Tutorial, #ModalDialog, #Notification, #ProcessingCard, the
  loading screens, #Watermark / #Version and #FloatingElement (top-bar menus such as the gear's Save / Load / Quit,
  dropdowns, hover tips and cards). Before 1.0.0 NFHub was added last and brought to the front, over all of them:
  the gear menu opened behind it (the user had to close NFHub to see it). Now it is inserted right after the
  highest screen layer found (normally #Card), so FM's menus, dialogs and loading screens show over it; none found
  (another FM build): over everything, as before, with a log line. The log names the layers above it once per run.
  Since 1.0.1 `PagePlace` sets left and top on every open: under #MainNav when it is a bar across the top; when a skin
  makes it a side column (more than 1.5 times as tall as wide), at #MenuBody's corner, else right of the column;
  anything not sane: 0 / 54. The log says so when NFHub is under 200 px wide or high.
  - *Click check.* 1 s after each open (put off while anything is in #FloatingElement / #ModalDialog) NFHub picks 5
    points of itself (middle, corners 12 px in). If one FM layer over it that is not a pop-up layer takes 3 or more,
    NFHub goes over everything for that open and says so. Idle pop-up layers let clicks through (FM's own screens sit
    under them), so this is a safety net only.
  - *Esc with an FM menu open.* FM closes its menu on Esc in its input update, before the runner's Update sees the
    key (the same order as Unity's TextField above). `FmPopupTrack` notes every frame an FM menu, dropdown (a
    non-tooltip child of `.floating-element-root` in #FloatingElement) or dialog (#ModalDialog) is open; an Esc while
    one is open, or was 0-2 frames before, is FM's: NFHub stays as it is. Logged the first 3 times.
  - When an FM menu first opens over NFHub, the shown tab goes to tabs.txt if it changed (`TabsCheck`): the gear's
    Quit Game is two clicks away now and NFHub gets no close on a quit.
  - The update note (top right, `Updater`) is hidden while NFHub is open; NFHub's top bar says the same. Since 1.0.1
  it follows light / dark paper once a save's players were read (`Th.FmLightNow`; dark on the start menu, which has
  too few labels to decide the paper for the run), and a second newer release in the same FM run replaces the waiting
  one.
- **Typing doesn't trigger FM's shortcuts** (0.9.3; before, "H" in the name box opened FMPedia).
  NFHub blocks what FM's own edit boxes block (native disassembly):
  - FM's boxes call `InputManager.OnExclusiveInputBegin/End` (`BindableEditBox.OnEditStarted` /
    `OnEditEnded`). In `GameInputManager` that blocks or unblocks the action maps in
    `m_actionMapsToDisableOnExclusiveInput`: "GameWorld", where FMPedia and the page shortcuts live,
    and "Navigation". FM does this under one shared key and flag.
  - NFHub must not share that switch, because its End would clear an FM box's block, and FM's End
    would clear NFHub's. So while NFHub's name box, the filter screen's FIND box or (1.0.0) its Save as preset
    name box has the focus, NFHub
    calls `InputManager.BlockActionMap` for the same maps under its own `InputRequestKey`. It calls
    `UnblockActionMap` when the box loses the focus or NFHub closes.
  - FM keeps a set of keys per action, so an action stays disabled while any key blocks it.
  - The flag is refreshed first thing every frame, in its own try.
  - FM's input dispatcher (`FMNavigationManager.InvokeInputExecutedDelegate`) also checks
    `FMNavigationManager.IsEditingText()`. That looks at FM's focus subsystem, which doesn't see
    NFHub's overlay, so a Harmony postfix makes it true while an NFHub box has the focus.
  - capa.log says "NFHub typing: FM shortcuts paused" the first few times.
- **Player detail:** click a result row. It shows:
  - the player's name. Clicking it always copies the name. It also opens the profile in FM
    (config `OpenProfileFromHub`) when all of these hold:
    - FM's name for the reference is exactly this player;
    - FM's report type is Player;
    - FM is not in a match or fantasy draft.

    The open makes the same `ManualSingleton<PanelManager>.Instance.Open(m_playerPanelRef,
    m_playerParamName, <fresh person value>, null, null, RebindMethod.None)` request FM's own
    person-click handler makes. It does not go through the link click.
  - a compact header (0.9.1: as tall as the pitch), left to right:
    - **the photo** from your facepack (see below), or the initials when there is none;
    - the name, age, birth date and preferred foot, the best positions (15+), then one grid
      with club (FM's short name, e.g. "Man City"), nation and value, then FM's facts about the player:
      height, squad number, personality, media handling, caps / goals, morale, contract end,
      wage, condition. A fact shows only once FM answers it. Each is a plain person property that
      needs no screen context. `FullContract` is a reference (FM.UI.ContractReference), so its
      parts are asked as child paths the way FM's own player header does:
      `FullContract.EndDateDescription` ("6/30/2030" or "N/A") and `FullContract.Wage.DisplayValue`
      (FM's own wage text in your currency, e.g. "$17.51M p/a"). Height shows cm and feet/inches.
      capa.log logs the first answers of each ("NFHub fact").
    - **the positions on a pitch** (attack at the top): a numbered dot for every rating of
      10+, coloured like FM (18+ green), the best one ringed;
    - CA, PA, growth ("none" from 28) and FM's stored perceived PA in a column.
  - **Live numbers (1.0.0, the CA fix).** The page showed the list's record (`PlayerInfo.Rec`: read at save load, in
    a new in-game month or with Read again), while the CA tile on FM's profile (`ProfileBadge`) reads the player live
    every 30 s. FM changes CA during the month (a newgen went 103 → 104 between in-game 7 and 11 Aug), so the page said
    103 next to FM's 104. Now:
    - `MemReader.ReadNow(p)` reads his record from his object (`p.Ptr`), checked against the list's stored index and
      unique id and shift-aware (`AtObj`: the same shift-aware read `IndexStillReadable` does, plus the stored-index
      check); null when it no longer reads as him.
      Main thread only: `AtObj` reads into the `_rec` buffer Game.Tick's lookups share. `Parse` copies what it keeps
      into a new record with its own arrays, so the page can keep it. No counters, no "mem lookup" lines.
    - `HubDetail` keeps it apart (`_dLive`, tied to the object it was read for; `Shown(p)` = the live record, else
      `p.Rec`). It is read in `ShowDetail` before anything is drawn and again every 30 s in `DetailTick` (`LiveTick`),
      and at once on every NFHub open (`Open` sets `_dLiveAt = 0`: FM's NFHUB button can land on a tab already showing
      him, which doesn't show the page again).
      The body is drawn again (it rebuilds the attribute rows) and NFHub's role estimate worked out again only when
      CA, PA, FM's perceived PA, an attribute, a position, or FM's cached best role in / out of possession or natural
      role (`BestIp` / `BestOop` / `NaturalRole`, which RoleModel reads) changed (`SameNumbers`). A failed read keeps
      what the page shows (no flipping between live and list numbers); the open's read failing shows the list's until
      a later read works. `CloseDetail` clears it. Nothing is ever written into `p.Rec`: sorts, filters, Compare and
      the index thread (`History.FromList` in AfterPublish) read it.
    - Everything on the page with his numbers uses the shown record: the CA / PA / growth / perceived PA tiles, the
      attributes and PA arrows, the pitch dots and "Best:" line, the starting position (the gold ring and the role
      tables FM is asked for: `RoleStartPos`'s best position and a Similar list's "plays there" 10+ check; ShowDetail
      reads him live before it picks the position, so the ring and "Best:" agree; a role-search page still opens at
      the position the list rated him at, `p.RolePos`), the hidden line, the feet, Determination / Leadership for
      NFHub's personality label, NFHub's role estimate (`RateBoth(..., rec:)` from `ComputeRoles` only; Compare and
      FM's profile keep the list's) and the "only from position rating 12" note. The CA change label is measured from
      the same earlier reading: live CA − (list CA − `CaChg`). The attribute marks use `AttrChangeShown` (HubRisers.cs:
      History.AttrChange's rule on the shown byte; History.AttrChange reads `p.Rec` and History.cs is left alone, the
      test project builds it with stubs).
    - **The note.** While the live CA or PA differs from the list's, a dim 10 px line under the CA value says
      "list 103 · read 7 Aug" ("list PA 148 …" / "list 103, PA 148 …" when PA differs). The date is the list's as the
      top bar words it (`ListReadDate(false)`: FM's exact date, "≈" for NFHub's estimate, or "today"; never "read N
      min ago", because the line is drawn only with the body and its minutes would stand still. With no game date
      known it says just "list 103"; the top bar keeps its minutes, repainted every 0.3 s), or "an earlier read" for a
      page whose player isn't in the list read since. It is there because the list, its CA filters, sorts, CHANGE,
      Compare and Similar players still go by 103: they must agree with the rows and the order they show, which a live
      read of the shown rows alone would break. Read again (or the read in a new in-game month) brings the list up to
      date and the line goes. The tile grows by the line (about 13 px) only while it shows.
    - **A page of an earlier list.** When a new list is published while the page is open (Read again, a new month,
      FM's NFHUB button opening NFHub in a new month: the page was picked before the read started), `SwapStalePage`
      moves it to his entry in the new list (same index, same unique id), once per list, the way a tab's page is shown
      again (`ShowTabPage`: the picked pitch dot kept; ShowDetail leaves the body's scroll alone). Before, the page
      kept the old object and hid its CA change and attribute marks ("open the player again"). Not in the new list:
      the page keeps the old entry (the Changes chip says "not in the list read again"). Staff pages do the same since
      1.0.1 (`SwapStaleStaffPage`); before, an open staff page kept the old CA, PA and attributes.
    - The role search's page check (`CheckListAgainstPage`) is skipped while the page's numbers differ from the
      list's (`LiveDiffers`, which includes FM's cached best / natural role): the list scored him with the old ones,
      so a "MISMATCH" would say nothing about the model.
    - capa.log: "NFHub detail: <name> (index N, CA 103 (live 104), PA 200 (live 200))" ("live not readable" when the
      read failed; "; live differs: 2 attributes" when only those moved); "NFHub detail: <name> changed while open -
      CA 103 -> 104" (and PA, perceived PA, attributes, positions, "FM's best / natural role" when they moved);
      "NFHub detail: <name> - the list was read again, the page moves to its new entry (list CA 103 -> 104)";
      "… isn't in the list read again - the page keeps the earlier list's entry"; "… no longer reads as him - the
      page keeps the numbers it shows" (once a page).
  - **Role ratings** (0.9.7; numbers and other clubs' players fixed in 0.9.8, numbers for every player in 0.9.9): FM's own table of the roles of a position, IN POSSESSION and OUT OF
    POSSESSION, best first, with FM's stars and FM's own number (20 = 5 stars, 19 = 4.5 ... 11 = 0.5; 1-10 youth scale). Click a dot on the pitch to
    switch position (gold ring; the best position first). Config `HubRoleRatings = false` turns it off.
    - FM keeps no role ratings with the player (three memory scans, matching FM's Key / Preferable sets,
      found no weight table); its native code answers `PositionalAbilitiesRoleTable` on request: a list of
      roleabilityrow (TacticsRoleName, CurrentAbilityStars, StarRatingString).
    - CurrentAbilityStars is a star range (MinValue, MaxValue), drawn by FM's own rule
      (FMStarRatingTemp.TryDisplayWidget): below 0 = unknown ("?"); above 10 = normal gold stars, minus 10;
      otherwise the youth scale (grey in NFHub); the rest counts half stars (17 = 7 half stars = 3.5).
    - That property needs four context values (PersonReference.GetContextsInternal): `human` (FM's root has
      it), `PositionMask`, `InPossession` and `team`. They sit on an empty scope node ABOVE the person
      (`Game.RequestWithContext`), as on FM's own panel. Under the person (RequestBuilder.AddContext, 0.9.7)
      the name "team" is the person's own property Team (names ignore case): FM replaced the manager's team by
      the player's club a frame later and sent the table again, every role "No Rating" - invisible for own
      players. JobString, MoraleString and SquadNumber need `team` too, which is why they never answered.
    - `team` = the manager's `Team`, as in FM's role panel (`team:human.Team`); any contract reference
      carries his person index (pair 0x50625059). `ManagedClubTeam` is used if `Team` doesn't answer.
    - **Empty lists are FM's own answer** (native gate 0x3137B50, checked live on Palmer): FM rates roles only when your
      club knows the player about 71% or better (own players, good reports, world reputation 8000+ unless he is
      an ex-player of your club) and only at positions of about 12+. Roughly 416 of 99,339 players in this save.
    - **FM's own role panel** on the profile shows the same number at the end of each row (0.9.9, `src/RoleNumbers.cs`): read
      from the row's star widget (`FMStarRatingTemp.m_unmappedMinValue` / `m_unmappedMaxValue`). Config
      `RoleNumbersInProfile = false` turns it off. Where FM shows no roles (Palmer), NFHub's blue list stands in that empty
      space instead (0.9.10, `src/HubProfile.cs`; needs `ShowProfileBadge`): the position selected on FM's pitch, with two
      tabs of its own. capa.log: "profile roles".
      Since 0.9.13 the dots of that pitch carry the player's position numbers (1-20, NFHub's colours, ringed when
      selected; `src/HubPitch.cs`, capa.log "position numbers"); `PositionNumbersInProfile = false` turns that off. Since 0.9.15 the "Positional
      Ability" tile of FM's player card (the pop-up over squad / tactics lists) gets a small numbered NFHub pitch over
      its 60x42 px mini pitch (`src/HubTipPitch.cs`, capa.log "player card"). Since 0.9.17 the other
      positions-suitability pitches (the Training screen's player header) get numbers sized to their 17 px slots
      (`Hub.SuitabilityTick`, capa.log "position numbers on FM's data_display-positions-suitability").
    - **Staff profile** (0.9.19/0.9.20, `src/StaffProfile.cs`, Panel `NonPlayerReport`): each row of FM's "Preferred
      Jobs" table (StreamedTable `roles-managerial / -coaching / -scouting / -medical`) gets NFHub's 1-20 rating for that
      job at its right end (the same ratings as NFHub's staff detail). FM's circle in the row is the person's job
      *preference*, not ability: `StaffRoles.*StaffRoles[].PropertyValue` 1-20 (1 = won't consider it), drawn as
      (value - 1) / 18 of the circle (checked through MCPFM for Landucci: Assistant Coach 20, Coach 15, Goalkeeping
      Coach 8, the rest 1). 0.9.19 showed that preference as a number; 0.9.20 shows ability and only logs the wish
      (capa.log "staff job rating"). The person comes from the card's own binding root (child `Person`), not from a
      ComponentElement named "ComponentElement" as on the player card (0.9.19 found nobody). The global binding root is
      named "." and has a parent of its own, so the climb stops below it by name (0.9.21; 0.9.20 searched from the global
      root and found Landucci only because his name matched the header). `RoleNumbersInProfile = false` turns the numbers
      off.
    - **NFHUB button** (0.9.19, needs `ShowHub`): on the player profile left of the CA tile ("OPEN IN NFHUB ›"), on the
      staff profile left of FM's Actions button. It opens NFHub straight on that person's detail (players or STAFF mode);
      someone not in NFHub's index is searched by name instead. capa.log "NFHub button".
      **Room check on the player profile (14 Dec 2026, `ProfileBadge.FitBadge`).** The badge (button + CA + PA, about
      421 px) is placed absolutely at the right end of Jonukas's name row (`.pf-namenszeile`, `right: 24`) and nothing
      made room for it: an unscouted player's stars block carries the skin's "Unknown" and "Scout player" box (about 95 px
      wider), so with a long name the button covered them and took their clicks (UI dump of 14 Dec: the skin's blocks
      end at x 1015, the badge starts at 966). The user picked: the button stays left of CA (their spot of 5 Dec)
      whenever it fits, else a small chip above the tiles; if even the tiles don't fit, they are hidden too. Review
      fix (14 Dec): the CA tile goes first and the PA tile stays while it fits alone (it is the on / off switch and
      the state caption of NFHub's numbers in FM's attribute panel); only when even the PA tile doesn't fit are both
      hidden.
      - Measured on every 0.25 s pass and in the 0.05 s look between them (the skin lays the row out again on FM's
        prev / next without a new badge). Skin edge = the largest right end of the row's other children (shown, not
        absolute, not ours). The button keeps 12 px clear of it (button room = the badge's right end - skin edge -
        12 px), the tiles only 4 px (tiles room = the badge's right end - skin edge - 4 px; review fix: with 12 px the
        tiles were hidden with nothing touching them), so they are hidden only when they would really touch the
        skin's blocks. Button = its width + 10, tiles = CA + 10 + PA, PA alone = its width (its 10 px left margin is
        empty space in the badge), each the width last measured while shown (defaults 136 / 286 / 139), so a hidden
        element (width 0) can't flip the fit back; our pieces never move the skin's blocks. Back to a roomier fit only
        with 4 px to spare, and only for the person and skin edge the fit was decided for (`_fitFor`, `_fitEdge`, review
        fix): a new person (FM's prev / next, another profile), or a first pass that still measured the last player's
        row, is decided without the 4 px.
      - Fit 0: as before (the button room holds button + tiles). Fit 1 (the tiles room holds the tiles, the button room
        doesn't hold both): the button is hidden and a compact "NFHUB ›" chip (`#capa-hub-chip`: the staff profile's
        button at 13 px, 24 px tall, `Th.Fm` gold, repainted when FM's paper changes; the same click) sits just above
        the tiles, right-aligned with them. Fit 2 (the tiles room is less than the tiles but holds the PA tile alone):
        the CA tile is hidden too and the PA tile stays at the right end; the chip stays. Fit 3 (not even the PA tile
        fits): both tiles are hidden, the chip stays. `ShowHub` off: no chip, only fit 0 (the tiles room holds the
        tiles), 2 or 3. With `PaTileClick = Popup` and the PA tile hidden (fit 3; Ctrl+F6 still works) the pop-up hangs
        off the badge, which spans the name row's height (a hidden tile's rect is 0 x 0 at the row's top), so it opens
        below the name row, not over the name. The vanilla (no Jonukas) spot is left as it was (no dump of it exists).
      - The chip is a child of the name row's parent (`.pf-lage`), added after `.pf-st-reihe` and brought to the front
        whenever it isn't the last child: that strip (the status flags, y 111..133 across the row's whole width) is a
        later sibling of the name row, so a chip hanging off the badge would sit under it and never get a click. If the
        flags reach the chip's left edge, it goes right after the last flag. It lives outside the badge, so it is hidden
        on every early exit of the pass, on `Detach` (no profile), with `ShowHub` off and on the vanilla header.
      - **The Personal page (1.0.1, `PersonAbove`).** Its template has no `#ComponentElement` that leads to a person, so the
        tiles were missing there. Then FM's header is asked (`#report-player-full-header-max-body`): from it upwards, the
        first part whose binding node has a child "Player" with a person. capa.log: "profile: the person comes from FM's
        header on #…", or "profile: no player found on #…" after 2 s. Built from the skin's own way to the player; seen
        in the game on 22 Dec 2026.
      - **NOT WORKING YET (in-game test 22 Dec 2026, build 2c5effa9): no tiles on Contract and Transfer.** `PersonAbove` finds nobody
        there: it wants a binding child named "Player" above the header; Contract has "Person", Transfer only two levels further up. The
        header's own node (the view key of `#report-player-banner-max`) has "Person" on all three pages. And FM's Load Game window
        opens UNDER the pop-up (it is in `#CardBody`). See N4, N9 in NFHub-bug-list.md.
      - **The Contract and Transfer pages (1.0.1, `OwnPages`, `PlainRow`).** FM opens a profile's other pages as panels of their
        own: Contract `PlayerContractCard`, Transfer `TransferStatus` (dumps of 22 Dec 2026). They show FM's plain player
        header under every skin, the same part as on Personal, so the person comes from it in the same way. The tiles sit in
        its first part (`#Frame` of `#report-player-banner-max`: the name block at the left, 560 units free right of it at a
        layout width of 2,087 units, a window about 2,560 px wide on this PC, then the status flags), with the same fitting rules; the chip goes into
        `#report-player-banner-max`. FM's template has two smaller banners, `-mid` and `-min`, for its standard and small layouts
        (by FM's settings below about 1,680 and 1,366 layout units, not window pixels; never seen on screen): found by class, the
        one with a width (FM keeps one it showed before, hidden, 0 x 0), and the fitting rules hide what has no room there. There is no waiting for the skin's name row there. A staff member's header is named
        `#report-non-player-full-header-max-type-player`: no tiles, one line in capa.log. `FindPage` walks the screen in the
        order FM paints it, the last page is on top; `FindPanel` (for `HubProfile`, `AttrProjection`) still gives only the
        profile's own part, and nothing while one of these pages is on top of it.
      - **No attribute panel on Personal, Contract and Transfer (`NoAttrPanel`):** the PA tile keeps its plain look there and a
        click opens the pop-up, also with `PaTileClick = Panel`. Before, Personal said "Attributes not shown" and the
        click switched the numbers on unseen. The pop-up closes on the way back to the attributes.
        It sits right above FM's screens (`Hub.PlaceAboveScreens`, the place `PlaceRoot` uses), so FM's menus and dialogs open
        over it; before it was on top of everything.
      - **Still without tiles:** Comparison has a small header of its own, Performance and Career have none, Development is a
        training panel (its list shows CA / PA), Reporting was not looked at.
      - **Waiting for the name row (1.0.1, `WaitForRow`).** The skin builds its header a moment after FM shows the page, and the
        tiles landed in FM's plain spot for about 0.25 s first. With the skin loaded they now wait up to 1.6 s (the skin
        gives up after 1.5 s), with a look every 0.05 s. A wait without a row (the skin's views without one) isn't
        repeated until a row was seen.
      - capa.log, once per person and fit, after the fit held for 2 passes: "profile badge: NFHUB button moved above the
        tiles for <id> (room 360 px for the button (12 px clear), room 368 px for the tiles (4 px clear), the skin's
        blocks end at x 1015 (.pf-hk-sterne); button and tiles need 423, tiles 287)", "profile badge: CA tile hidden
        for <id>, PA tile kept, NFHUB above it (room 280 px for the tiles (4 px clear), ...; tiles need 287, PA alone
        139)", "profile badge: CA / PA tiles hidden for <id>, NFHUB above them (...; tiles need 287, PA alone 139)",
        "profile badge: NFHUB button back left of the CA tile for <id> (room n px for the button (12 px clear), ...;
        button and tiles need 423)" ("; chip after the status flags (they end at x n)" when so, only while the NFHUB
        button is on). With `ShowHub` off the fit 2 / 3 lines have no "NFHUB above it / them" and end with "; NFHUB
        button off", and the way back to fit 0 logs "profile badge: CA / PA tiles shown again for <id> (room n px for
        the tiles (4 px clear), ...; tiles need 287; NFHUB button off)". "profile badge: NFHUB chip attached #n (in
        .pf-lage, k children)". A failure: "profile badge fit" (once), and the badge shows as before.
    - **Numbers for every player** (0.9.9, `src/RoleModel.cs`, `RoleData.cs`, `RoleLive.cs`): where FM gives none, NFHub
      works them out with FM's own formula and shows them in **blue**. FM's own answer always wins.
      - Fit = attributes by role (key 16, preferable 4, unwanted 3 as 100 minus the attribute), cut by the position
        rating; role ability = CA x fit / the player's best fit (FM stores it: P-0x15 in, P-0x14 out of possession);
        score = x 220, a few hidden attributes, recent form (16 match ratings behind P-0x180 +0x88); number = score
        against the manager's club: reference = 96% of [[club+0x100]+0xC4] (65 clubs use another value,
        [[club+0x108]+0x1C8], for players who aren't foreign there: first or other nationality = club +0xD8 or +0xE8), at most 35000 (score/reference in % ->
        11-20). Out of possession is also scaled by position familiarity and blended towards the best position.
      - Checked: 146 of 146 scores and 126 of 126 numbers of the rows FM had cached for ten players (with FM's judge, a
        staff member whose eye for ability is part of FM's number; NFHub leaves the judge out, so a number can differ
        from FM's by 1), and FM's stored best fits for 99.5% of all 99,339 players.
      - The tables are compared with FM's stored fits (below 97%: off), and every list FM does rate is compared with
        NFHub's numbers. capa.log: "NFHub role model", "NFHub role check".
      - Other FM builds (0.10.19; FM's 9 Dec 2026 patch: game_plugin.dll image 402,440,192 instead of 407,478,272):
        nothing is read at the old build's game_plugin addresses (date, average rating, season start); the date is FM's
        top-bar date and form is measured against 7.0. NFHub's numbers are shown only once FM's own agree: 30 rated
        rows from 3 players, 95% exact and 99% within 1 (players FM rates, opened in NFHub's detail). The check keeps
        running on the latest 400 rows (a row FM or NFHub now rates differently replaces its old sample) and hides them
        again if they stop agreeing. Numbers worked out late (FM's date wasn't known yet) are compared then too. An agreeing build is remembered in the config
        (`RoleModelAcceptedBuild`, Diagnostics), so it shows from the start next time. Until then the roles note says
        how far the check is. capa.log "NFHub role model: ACCEPTED / NOT accepted".
      - **FM's judges and play style** (0.10.26, `src/RoleJudges.cs`): FM's number is what one of the manager's staff
        judges. On FM's 9 Dec 2026 build NFHub now reads who that is, and FM's dates again (game_plugin: date 0x5883560,
        average rating [0x58CCA68], save start [[0x58DFDE8]+0x154]; home-player reference [[club+0x108]+0x1E8]; the old
        build's addresses are unchanged). FM's 15 Dec 2026 build (0.10.28; image 412,086,272, stamp 0x6B1BD38E) is the 9 Dec code
        moved a little: date 0x5884560, average rating [0x58CDA68], save start [[0x58E0DE8]+0x154], home value still +0x1E8.
        Found by matching the form function (now 0x31BCC30) and the role and judge functions saved from the 9 Dec build
        instruction for instruction in the file on disk (same record offsets; three protected helpers they call were
        re-scrambled by FM's protection but read the same offsets), then reading the three values read-only in a live
        save: 26 Aug 2026, 442,776 ratings averaging 6.743, save start 13 Jul 2026.
        - Own players (his club or contract is the manager's club): the holder of club responsibility 0xA2 (club-wide,
          team key 0xFF, in [[club+0xB0]+0x48] -> pointers to {u32 person +0, u8 responsibility +4, u8 team key +5,
          u8 +9: 1 = person index, else id}); not found: the first team's assistant manager (job 20/21) with the best
          J(JPA)+J(JPP)+J(JSA) (P-0xD4, P-0xD3, P-0xBE; J = (raw+2)/5, at least 1). Other players: the staff member on
          the manager's first scouting record of him ([H+0x110, +0x118) -> {+0 player, or a stub with id -1 and his
          person index at +8; +8 staff}) whose job is at the manager's club or a linked one. Other clubs' players with
          no such record (0.10.27): the first team's assistant manager, as above, even when a 0xA2 holder exists. FM's
          player-page role table (PositionalAbilitiesRoleTable, built by 0x31ACF90 through GAME_PLAYER::GetValue
          0x316BB30) asks JudgeFor 0x16B7550 and, when that gives no one and the player is famous (0x16E3D00) or known
          (0x31BCE30), 0x1279450(team, 4) = 0x1279A00 mode 4 = that assistant manager. Only FM's tactics cells
          (IpRoleRow 0x31ADF70 / OopRoleRow 0x31ADAF0) fall back to the 0xA2 holder. No assistant manager: the 0xA2
          holder.
        - Play style (from day 300 of the save): the manager's style group (the human's 'tppn' property isn't decoded
          yet: left out, its bytes logged; else the team's tactic entry, else manager +0xE8) picks 4-5 attributes;
          s = (sum - 50 - first-team reputation term) / 2, -3..3, with FM's floors (days at the judge's team / 50;
          young players below the PA his club has seen) and the judge's walls. A goalkeeping-coach judge gives none.
        - Checked read-only against FM's own role rows: a friend's save 6,408 of 6,409 exact; the user's Chelsea save
          (0xA2 holder a goalkeeping coach, so own players without play style) 5,671 of 5,671 with 0.10.27: squad 893
          of 893, scouted players 4,452 of 4,452, unscouted players of the other 19 Premier League clubs 326 of 326
          (0.10.26, which gave them the 0xA2 holder: 269; the code before 0.10.26: 86% overall). In game 52 of 52 over
          5 players (3 unscouted, 2 own). This save can't tell a judge of 15 from 16 for those rows; the code says the
          assistant manager. Left out: FM's second block when no one is found and the player is neither famous nor
          known (0x11BDD40 -> the first team's 0xA2 holder; FM shows no row for most of them), loanees' s/3
          (0x1CBD100), judges at linked clubs (counted in capa.log), national teams, scout-report values, ties between
          assistant managers. capa.log "NFHub role model, FM's judges".
      - National teams (0.10.19): FM's reference for a team that is no club's first team isn't known. The scores are
        worked out without one, and the reference is the one FM's own numbers fit best (1000-35000, the middle of the
        best run), accepted by the same check (per team and save) once FM's numbers pin it down: the best run at most 5%
        wide and not open towards 1000 (only 11s fit every reference from some value up; all 20s every one down). The
        Norway log of 9 Dec suggested about 31,200-32,000.
      - Per team (0.10.23): a manager with a club and a national team (Chelsea and Norway, 11 Dec) moves between
        their NFHUB tabs, and FM rates the page against the tab's team. Each team's check is kept while the other's
        runs and carries on when its team is back (`OwnKept`, `OwnInfoOf`; capa.log "team N's check carries on"), so
        a club page no longer throws away the national team's learned reference. The role list's ≈ numbers use the
        check of the list's team, which since 1.0.1 is only ever the team FM confirmed in this open (`ListTeamId`). A new save starts every team over.
      - National teams leave recent form out (0.10.19, `Save.NoTeamForm`): FM rated Mbappé (form +5% in NFHub) one too
        low and Berge (form -3%) one too high. His 16 match ratings read from memory (average 7.41, form base 7.0: FM's
        own average rating 6.757 and season start 1 Jul were read too, so the base isn't the cause) reproduce NFHub's
        logged scores exactly; scoring the team's side without form fits Messi + Mbappé + Granaas on 28 of 29 rows at
        one reference (30,963-30,970), with form 25 of 29 (a level correction of 28+ fits 26). Out of possession still
        divides by the score with the plain form average (the "without" side). The check scores every row both ways:
        capa.log "NFHub role model, form for team" and "scores ... with form ..." in each role check.
      - Still off in that log, not explained by form: Schjelderup's two lowest rows (one too high) and Granaas's 4th
        out-of-possession row (18,700 = 13 where FM shows 12).
      - Not covered: the youth scale 1-10 (only FM's own young players, whom FM rates itself), potential numbers (FM's
        play-style term: 0.10.26, above). Most players are 11-13 at a top club: the number is relative to it.
        Two in-possession and ten out-of-possession role names are guesses until FM shows its own.
      - Research data and scripts: `research/roles/`.
    - **Role search** (0.10.23, `src/HubRoleSearch.cs`): FILTERS has a ROLE part under POSITIONS. It lists FM's
      tactic roles by pitch line, in possession (49 buttons) or out of possession (39), and FIND knows them by name,
      line, position and older names ("inverted", "bpd", "f9"). Only the lines of the picked pitch positions show
      (any number of them; none picked: a hint), plus the picked role's line when no picked line holds it, so it can be
      unpicked (9 in-possession roles sit on two lines, e.g. Wing-Back: the other line never pops in); FIND typed shows
      every line it matches. POSITIONS is 450 px wide for the lines (user's pick, 11 Dec), down to 330 on a narrow
      screen. Picking a role keeps the players FM would rate in it
      (position rating 12+ after FM's adjustments, at any position the role is played at; with pitch picks that carry
      the role, only those) and sorts them best first. The list gets a ROLE column with three parts:
      - **Role ability**: the role score without form ÷ 220, on the CA scale (`RoleModel.ScoreBest`, `Ability`).
      - **Position**: where he is best in the role.
      - **≈17 in blue**: NFHub's estimate of FM's 1-20 number. Shown from the start (the user's choice), not only
        once the page's check accepted the numbers.

      How it works:
      - The order uses the raw score without form, so the query reads no memory. The score is kept on PlayerInfo per
        role and positions, and the order doesn't move after a match.
      - A sort and filter run over all 94,000 players takes 2-5 ms on a PC (harness).
      - "Role ability at least" (100+-160+) filters on the ability.
      - The ≈ number is worked out as on the player page (form, age on FM's date, the club's reference for him;
        `MemReader.ReadRoleTeam` + `ReferenceFor`, read once per page), for the rows on screen only.
      - It follows the team, FM's date and the page's check every 0.5 s without a new query. 1.0.1: the team is asked
      from FM on every open while a role is picked. Until the answer (normally a few frames) there are no ≈ numbers;
      with no answer in 4 s the note says they wait until NFHub knows your team.
      - It is hidden in these cases:
        - for your own club's players (FM rates them itself, the young ones on its youth scale);
        - for a national team until FM's numbers on the player pages pin its reference down. Its numbers are then
          worked out at the page's best fit (a run at most 5% wide), not only once the page's check accepted it.
          Norway (11 Dec 2026, FM's 9 Dec build) fits to 0.2% with 30 of 30 numbers within 1, but stays near 80%
          exact, so it is never accepted (95%);
        - when the page's check finds NFHub's numbers more than 1 off on over 10% of 30+ rows (a club and a national
          team alike).
      - The note under the list gives the reason while numbers are hidden: nothing learned yet, not pinned yet (with
        the range that still fits), or too often more than 1 off.
      - Opening a player from a role list opens his page at the list's position.
      - Harness (11 Dec 2026, 94,000 made-up players): `ScoreBest` equals `RoleModel.Rate`'s row for every player ×
        position × role, with and without form, club and national team: 107 million checks, 0 mismatches.

      capa.log lines:
      - "NFHub role search: ... N of M players, K scored now, query X ms"
      - "NFHub role list numbers: shown / hidden - why"
      - "NFHub role list: n ≈ numbers worked out for this page ..."
      - "NFHub role list check: <player> <pos> <role>: page a (score) / list b (score)", which compares the page's
        number for an opened player with the list's
    - The stars are FM's: compared with your team, and as far as your scouts know the player.
      capa.log: "NFHub roles: ..." and "NFHub role row: ..." for the first few.
  - every attribute with its estimated value at PA (no arrows from 28), plus hidden attributes and the eight
    personality attributes
  - **Personality and media handling for everyone** (0.9.3). FM shows "Scouting Required" for
    unscouted players. NFHub works both labels out from the hidden personality attributes and shows
    them in **blue**. Where FM knows the label, FM's own label is shown in white instead, and capa.log
    compares the two ("NFHub label check: N of M agree"; disagreements are logged with the values).
    - Memory (read-only, live save): person **+0x70..+0x77** = Adaptability, Ambition, Loyalty,
      Pressure, Professionalism, Sportsmanship, Temperament, Controversy, each 1–20, for players and
      staff alike. Checks:
      - all 20,000 players sampled are 1–20 there;
      - staff +0x70 equals the Adaptability FM shows (every manager checked);
      - known players fit: Balotelli Controversy 20, Ronaldo Professionalism 20, Ferguson Loyalty 20
        and Temperament 7. Alphabetical order would give Balotelli Controversy 6, so it is ruled out.
    - Rules (`Personality.cs`): the community rule set traced back to the SI forum guide and its
      spreadsheet, checked against FM19–FM23 data (fmscout, steamah, kerlon, FMSLife, sortitoutsi,
      efem). First match wins, Balanced is the fallback.
      - Labels only newgens get (Temperamental, Slack, Mercenary...) are skipped for database players: the
        list and filters use memory's newgen bit (0.10.22), the player page FM's `Regenerated` once it answers.
      - Model Professional and the leader labels need age 23+.
      - "Devoted" (favourite club) shows as Very Loyal.
      - Media handling has a primary style (Outspoken, Evasive, Level-headed, Media-friendly) plus a modifier
        (Unflappable, Reserved). FM27 shows no Short-tempered, Volatile or Confrontational. Since 0.10.23 a hot head
        is "Outspoken", followed by the calm primary unless that is Level-headed or his Controversy is 15+
        ("Outspoken, Media-friendly"; Østigård, Tem 6 Con 16: "Outspoken" alone, as anyone with Controversy 15+).
        A hot head means Temperament 6 or less, or 7 with Sportsmanship 7 or less. Checked on 133 sets of values FM
        labelled (128 players, logs of 9-11 Dec 2026): all agree, against 115 with the community rules' Volatile /
        Confrontational. Those samples had nobody who is both Media-friendly and Unflappable: FM writes that pair the
        other way round, "Unflappable, Media-friendly" (one player in the December 2026 logs, seen twice), and so does
        NFHub since 1.0.1. Evasive stays first. No sample had Temperament 1-2, so Outspoken there is a guess. Harness: the real
        `Personality.Media` on those samples, plus 28 million value combinations that all give known parts.
      - Checked against FM's labels: Foden "Fairly Ambitious" / "Level-headed" and Donnarumma
        "Fairly Determined".
      - Media handling was rougher before 0.10.23: Ryerson (Con 8, Tem 6) is "Outspoken, Evasive" in FM, NFHub said
        "Evasive, Volatile" (two primaries at once, no Volatile at Tem 6). The 0.10.23 rule gives FM's label. Since
        0.10.19 capa.log counts personality and media
        apart ("NFHub label check: … (personality a/b, media handling c/d)"), logs media hits with their values
        ("mediahandling sample"), and checks listed players too ("NFHub mediahandling check (list)", first 400), to
        tune the rules from one run.

  "‹ Back to results" or Esc returns to the list. Club, value and the facts are shown only when
  FM's name for the reference matches the memory record. Otherwise they are hidden. Since 1.0.1, once the reference
  self-test has passed, one such person only loses his own FM answers (`NameMismatch`, `ReferenceRefused`: nothing
  more is asked for his index in this save); a second person who doesn't match, or a mismatch before the self-test
  passed, switches person references off for the launch. FM has no club for a player the list has at one (released
  since the read): since 1.0.1 the page says "Free agent" after a second, if his contract pointer in memory is empty
  too (`ClubGoneTick`).
- **Photos** come straight from the facepack files on disk, never through FM's image
  bindings. The file is `<unique id>.png`, where the unique id is the one in memory
  (person +0x0C). The DF11 megapack and similar packs name every file that way, and their
  config.xml maps it to `graphics/pictures/person/<id>/portrait`.
  **0.10.8 (src/Facepack.cs; the user's friend has another pack):** any pack FM can show is found. A background
  search from the game's start goes up to 6 folders deep under the graphics folder of FM's user folder (**0.10.12**:
  `Documents\Sports Interactive\Football Manager 27`, FM27's own, where its saves go; the user folder of the last
  save in FM's preferences, `%LOCALAPPDATA%\Sports Interactive\Football Manager 27\Preferences\version N\last_saved_*.xml`,
  for a moved user folder; and the old `Documents\Football Manager 27`. 0.10.8-0.10.11 searched only the old one and
  missed packs installed where FM reads them. Also 0.10.12: any folder whose pictures are mostly named by id counts
  as a pack whatever its name, except below logo / kit / flag / club / competition... folders; config.xml quotes may
  be ' or "; a pack reached twice through a junction is kept once) (also the
  plain `%USERPROFILE%\Documents` and OneDrive's Documents when Windows' Documents is elsewhere). A folder whose
  config.xml maps person pictures is a pack (its own folders aren't searched further). Its map is read: a file
  named other than `<id>` (DF11 has 60 such of 264,000; some packs use names or subfolders) is found through the
  map. A folder named like a face folder (faces, portraits, cutout...) without a config.xml counts too, files named
  by id. PNG or JPG. The log says "facepack: N pack(s) found in S s: ...". Config `FacepackFolder` sets the
  folder(s) to search instead, separated by `;` (a pack itself, or a folder with packs below it).
  Newgens and anyone missing from the pack show initials. The last 12 photos stay loaded.
  **Never put FM link text into an `SIText` outside FM's own screens.** Clicking it runs FM's
  `PersonReferenceClickedHandler`, which needs a team context from the surrounding screen.
  Outside a screen that lookup throws inside FM's data update and FM shuts down (seen in
  0.5.0 and 0.5.1).

- **PLAYING TIME (0.10.23, `src/HubPlaying.cs`).** The user, on the CLUB list: "add playing time from the contract
  here". A column between CONTRACT and VALUE (players and CLUB modes) with the playing time agreed in the player's
  contract, asked from FM for the rows on screen like CLUB and VALUE:
  - FM's `contract` reference (schema.tsv, 129 properties) has `AgreedPlayingTime` and `AgreedPlayingTimeDescription`
    (no ...Text / ...String). `PlayingPaths` lists the reference's properties once (`ContractReference.GetPropertiesInternal`,
    logged) and asks `FullContract.AgreedPlayingTime` only (the description is a long sentence). FM answers a record
    (DynamicReference) `{ DisplayValue "Important Player", SortValue 23 }` (MCPFM bridge `/player?props=...`, 11 Dec);
    the first build showed its type name "SI.Bindable.DynamicReference". The cell shows `DisplayValue` (capa.log "NFHub
    playing time": the first 12 answers with type and sort value). Players FM's scouts don't know answer "Scouting
    Required": not compared with memory, memory's words shown instead (see "The cell" below).
  - Free agents (no contract in memory) show "–" and aren't asked. Answers are kept per player for the in-game date.
  - Memory: the second build compared each answer with the contract's first 0xB0 bytes (P+0xA8, [C+8] = P) and
    found the byte: **contract +0x54** = FM's code, 92 of 92 players (1 Star Player, 2 Important Player, 3 Regular
    Starter, 4 Squad Player, 7 Fringe Player, 10 Breakthrough Prospect, 11 Future Prospect, 15 First-Choice
    Goalkeeper). `PlayerInfo.PlayTime` reads it with the contract (MemIndex `ReadContract`, and again with the
    listings pass `RefreshListedIfOlderThan`, so renewals show within a minute of opening NFHub).
  - The cell: FM's own text when it shows one; else memory's words for the code (players FM's scouts don't know,
    for whom FM answers "Scouting Required" - the user marked those in red); "Scouting Required" (dim) only while
    the code has no words yet. Code -> words: a seed of the 8 codes above, then every FM answer teaches the pair
    (`_ptLearned`, majority per code) and FM's order (`SortValue`, per code), read from the same contract in
    memory in `PlayingTick` after the reference self-test passed (a failed self-test drops them all). Codes in
    memory nobody on screen has are asked in the background (`PlayingLearnTick`: per code the manager's own
    player first, then the highest CA; 4 asks every 2 s, at most 8 players per code and 150 per save; keys
    released after 6 s, on close and on a new save). capa.log: "NFHub playing time memory codes" (every code
    with its players), "code N = ..." (learned), "NFHub playing time check: a of n FM answers agree".
  - Learning rules (reviews of 943f9a7 and a9e078d): every player votes once for the words he answered (`_ptVoters`),
    agreeing or not; a code's words (`_ptWordsOf`) change only when other words have more players behind them (a
    tie keeps them); the 8 verified codes never take other words (a disagreeing answer is only logged). FM's order
    is kept per words (`_ptSortByText`, first answer), so a code's order always follows its words. Since 1.0.1 also per code
    and words (`_ptSortByCode`): two codes can share their words. The other codes have words from the start since 1.0.1
    (`PtNames`): FM's `game_plugin.dll` maps 22 names to codes (1 STAR_PLAYER, 2 IMPORTANT_PLAYER, 3 REGULAR_STARTER,
    4 SQUAD_PLAYER, 5 IMPACT_SUBSTITUTE, 6 SQUAD_PLAYER_FMT, 7 FRINGE_PLAYER, 8 FRINGE_PLAYER_FMT, 9 EMERGENCY_BACKUP,
    10 BREAKTHROUGH_PROSPECT, 11 FUTURE_PROSPECT, 12 HOT_PROSPECT_FMT, 13 YOUNGSTER, 14 B_CLUB_REGULAR,
    15 FIRST_CHOICE_KEEPER, 16 ALL_CUPS_KEEPER, 17 DOMESTIC_CUP_KEEPER, 18 CONTINENTAL_CUP_KEEPER, 19 CUP_KEEPER_FMT,
    20 BACKUP_KEEPER, 21 EMERGENCY_BACKUP_KEEPER, 22 SURPLUS_TO_REQUIREMENT; read in the file on 22 Dec 2026, no address
    is used), and FM's order runs 24 down to 3 over the same 22. The four `_FMT` codes (probably Football Manager
    Touch's) were never seen on a player and their words aren't known, so they are left out. FM is still asked about the
    codes of `PtNames` and its words replace NFHub's. An answer that says nothing about the code is logged ("FM's answer for
    code 9 says nothing about it", "FM has no value for code 9"). Loans (after the user's tests, 11 Dec): a loanee
    shows his own club's contract and an **L stamp** after it (`RowUi.Ln` in `RowUi.PlayingBox`, `PaintLoanStamp`:
    memory's loan (`PlayingOnLoan`, worked out in `PaintPlaying`), off when FM's live club says he's back (as CLUB drops
    its tail), on when FM answers "Out On Loan" - memory's clubs are read with the list, once a month, so a loan the
    manager made since shows only in FM's answer (review of 228615e); the Skin legend explains it). The user: "what about his
    contract playing time and if he is on loan put L tag next to his playtime same as newgen tag"; asked which of his
    two playing times, the user picked the contract over the loan deal. FM's profile shows Amar Dedić (Lyon, on loan
    from Newcastle) as "Squad Player", from his Newcastle contract. For the manager's own loaned-out players FM says
    "Out On Loan" - its word, not a code: the 21:04 run's "NFHub playing time (loan)" lines (a log of build ef565357)
    showed all 5 of Chelsea's with ordinary codes (Lacroix 4 Squad Player, Sands 13 Youngster, Bernal 11 Future
    Prospect, Derry and Rabbaj 10 Breakthrough Prospect), and no code is held only by loanees. Their loan deals differ
    (bridge `Club.PlayersOutOnLoan`, `LoanContract.AgreedPlayingTime`: Squad Player, Important Player, Important
    Player, Regular Starter, Squad Player); NFHub doesn't read the loan deal. So `PlayingHidden` treats "Out On Loan" as
    "Scouting Required": memory's words shown (dim FM text only while the code has no words), nothing learned, no
    `_ptSortOf`, the row sorted by his code; the background asks skip the manager's own loanees (all loanees while no
    club is known). Since 1.0.1 both texts are known in any FM language: the record's SortValue is 1 for "Scouting
    Required" and 2 for "Out On Loan" (`NotePlayingWords`), and the player page's personality and media handling go by
    the words learned there (not tried with FM in another language yet). History: the first build showed "Out On
    Loan" for every loanee and sorted him there; ef565357 (cd4bb71) showed FM's "Out On Loan" for the manager's own
    loanees and let it name only a code held only by loanees (`_ptLoanOnly`, gone). A row whose FM
    answer (shown) differs from memory's words sorts by FM's answer (`_ptSortOf`, at the words' order as other rows
    get it); a new in-game date drops those (also before a sort: `EnsurePlayKeys` checks the date) and sorts again. Waiting answers are dropped on a new in-game date and on close. Once FM has
    answered for every code (or nothing is left to ask: tries used up, nobody left to ask, 150 asks) the background look runs every
    30 s instead of 2 s; every 5 s while FM's references or the self-test aren't ready.
  - Sort (the user: "also i can sort the playing time column"): `SortKey.Playing`, FM's order (`SortValue` per
    code, else `PtNames` by code, else `PtSortSeed` by words: Star Player 24, Important 23, Regular Starter 22, First-Choice Goalkeeper 21,
    Squad Player 20, Impact Sub 19, Cup / Domestic / Continental Cup Goalkeeper 17 / 16 / 15, Fringe Player 13,
    Backup 11, Breakthrough Prospect 10, Future Prospect 9, Youngster 7, Emergency Backup 6 (the
    goalkeeper's, code 21: 5), B Team Regular 4, Surplus to Requirements 3, Out On Loan 2 - `FullContract.PossiblePlayingTimes` of the Chelsea squad via the bridge;
    B Team Regular and code 21 from FM's answers in the 22 Dec logs); highest
    first; free agents and codes without words last.
- **History probe (0.10.23, log only).** For risers / fallers: FM's person property `AbilityProgressHistory` (what
  its Development tab draws) answered an empty list for all 11 players of the 11 Dec run, own Chelsea players
  too; `ProgressionFactor` answers 2-5, `DebugProgressObservations` nothing, `CanViewPlayerDevelopment` never.
  Probe 2 logs the context values `PersonReference.GetContextsInternal` declares for them (the role table as a
  control) and asks again with `team` where declared. Result (11 Dec 19:15 run + MCPFM bridge): `AbilityProgressHistory`
  needs only `human` and stays empty for all 39 Chelsea players even with human + team. FM's Development graph is the
  `trainingProgressReport` type (`AbilityGraphDataRecent` / `Full`, `AbilityProgression`, `ProgressionSummary`) at
  `PlayerTraining.ProgressReport`, which waits for the contexts `Judge` and `RoleMask` (bridge `/schema?type=playertraining`).
  Probe 3 asked it with Judge = the manager and RoleMask 0 / all bits / none: no answer (it also needs human +
  team). Through the bridge with Judge, RoleMask and human + team it answers, for the own squad only:
  `Available` false and both graph lists empty for all 39 players; `AbilityProgression` -1..2 with
  `ProgressionSummary` ("Has improved over the last three months."), a coach's 3-month verdict, not numbers.
  So FM keeps no usable CA history for the database; risers / fallers need NFHub's own snapshots. The probes were
  removed again (same version).
- **Similar players and Compare (1.0.0, `src/Similar.cs`, `src/HubSimilar.cs`, `src/HubCompare.cs`).** Memory only:
  no FM request, nothing written. Config `HubSimilarCompare` (true; false hides the page's **Similar players** and
  **+ Compare** and the top bar's COMPARE (n)) and `HubSimilarTop` (200; 0 = keep every player that passes the filters).
  - **The score** (`Similar.Score10`, pure, no Unity): shape, not level. Over the scored attributes with weights w
    (W = Σw), on the raw 1-100 values: the target's weighted mean mT = Σw·t / W and devT = t − mT (kept on the
    target); for a candidate mC = Σw·c / W and d = √(Σw·((c − mC) − devT)² / W); score = clamp(round(1000 −
    PerRaw·d), 0, 1000) in tenths of a percent, shown as (score + 5) / 10 %. 5 raw points = 1 FM point, so PerRaw 20
    = each 1-20 point apart on average takes 10% off; 100% = the same strong and weak points. -1 (not compared): a
    man and a woman, a keeper and an outfielder (each by their best position, `BestPos`: SW skipped, a keeper wins a
    tie), or W = 0. CA and PA are not in it: the CA / PA columns and the PA chip handle level.
  - **Attribute sets** (MemReader.AttrOrder indices; checked against Model at the first list, capa.log "attribute
    sets match the player page (36 outfield, 38 keeper)"): outfield 36 = Technical {27 0 1 2 22 35 3 4 30 5 7 8 9 23}
    + Mental {45 17 43 52 53 18 51 26 40 6 20 28 10 29} + Physical {34 46 42 39 50 38 37 36}; keeper 38 = Goalkeeping
    {12 13 14 31 22 11 15 19 7 33 21 32 16 35 8 23} + Mental + Physical. Never scored: the feet 24 / 25, hidden
    41 44 47 48 49, the 8 personality values, and for outfielders the 11 keeper-only ones (`KeeperOnly`). Compare
    shows all of them.
  - **Weights** (`Similar.Build`, once per target). With trusted role tables (`RoleModelOk()`): up to 2
    in-possession roles FM offers at the position (`RoleData.IpAt`): the player's natural role first when it is one of them,
    then the highest `RoleModel.Fit` (internal since 1.0.0; a tie: the lower bit); and 1 out-of-possession role
    (`OopAt`, highest Fit) at `OopFactor` 0.5. A role shares FM's table weights out over its lists: key 16 / |Key|
    each, preferable 4 / |Pref|, unwanted 3 / |Inv| but never more than a key attribute's share (Centre-Back's only
    unwanted attribute, Passing, would outweigh its keys). w = `Floor` 0.5 + the roles' sum (one role adds 23 in all,
    so the floor is about a quarter). The key set = the roles' key attributes that are scored (Compare's bright
    captions and "Best in"). Without trusted role tables (another FM build): w = 0.5 + 3
    on the key attributes of NFHub's position group (`Model.Weight(group, attr, 24) == 1.0`; GK 0, CB 1 / 3, FB 2 / 4
    / 13 / 14, DM 5, CM 7, ST 12, AM the rest), and those are the key set. Constants in one place (Similar.cs):
    `PerRaw` 20, `Floor` 0.5, `OopFactor` 0.5, `IpRoles` 2.
  - **The button** (`StartSimilar`): the position is the page's ring (a pitch dot the user clicked), else
    `BestPosition`. A new PLAYERS tab (`NewTab(mode, why, init)`: init sets the filters before its one query) with
    removable chips: Like <name> (the target by Index + Uid in `Filters.SimIdx / SimUid / SimPos / SimName`, never the
    object), Pos <pos> 15+ (10+ when the target is below 15 there), PA at least max(1, CA − 20), and Foot left / right at ML,
    MR, AML, AMR unless two-footed (both 15+, or equal raw: `WideFoot`); the target's own gender; sort SIMILAR, highest first.
    All 8 tabs in use: a note on the page, nothing replaced. Compare empty: the target goes into slot 1.
  - **The query** (`Requery`, the role search's template): `SimPrepare` first (the target through
    `MemReader.ByIndex` + `SamePerson`; not found: the chip says "(not found)", the tab name leaves that out, nothing
    is scored, the sort falls back). The score is the LAST test of the loop: only players every other filter keeps,
    never the target itself. Then `CapSimilar` (`Similar.Cap`: score, then CA, then Index; the found count, best, 10th, last
    kept, p50 / p90 / p99 for the note and the log; cut to HubSimilarTop), then the user's sort. Stamp cache:
    `PlayerInfo.SimKey / SimScore` hold a score for `_simStamp`, which goes up when the target, its position, the
    player list (a new array) or RoleModelOk() change, and on another save (never 0: a new PlayerInfo has SimKey 0).
    Back on a Similar tab on the same list nothing is scored again. With no target and a new list read, the old
    target and list are let go (`SimDropOldList`; Compare's `_cmpAllSeen` too while nobody is picked). Sort fallback
    when the target goes (chip ×, not found, Clear all, a preset, STAFF): ROLE while a role is picked, else PA (CA
    in CLUB). A row opens the player's page at the compared position when his shown (live) rating there is 10+, else
    at his shown best position (`RoleStartPos`). Speed (smoke test, 105,327 players): all scored in 29 ms, a target
    built in 0.003 ms, a list with the button's chips 0.6-9 ms.
  - **Columns** on a 1,920 px screen: a row gets 1,920 − 2 × 16 (NFHub's sides) − 2 × 1 (Skin: the sheet's hairline)
    − 2 × 8 (Skin: the list's sides) − 8 (Skin: FM's scroll bar) − 2 × 10 (the row's sides) = 1,842 px (Classic: no
    sheet edge or list sides, Unity's ~13 px bar: 1,855). Cols without ROLE, SIMILAR and CHANGE: 1,774. One function
    owns the room the three extra columns take, `SyncOptionalColumns` (HubRisers.cs, called last in RenderPage,
    RenderStaffPage and ShowModeSections; staff untouched): PLAYING TIME (190) hides while 2 or more of SIMILAR (72),
    ROLE (136) and CHANGE (72, after PA) show; CLUB gives up 8 px while SIMILAR or CHANGE shows, 30 px while all three
    do (`ClubTrimOne / ClubTrimAll`). Skin sums: SIMILAR 1,838, CHANGE 1,838, ROLE + SIMILAR 1,784, CHANGE + SIMILAR
    1,720, CHANGE + ROLE 1,784, all three 1,834; ROLE alone 1,910, unchanged by 1.0.0 (the four states before CHANGE
    come out as they were).
    The cell: "87%" in the tier colour of 2 × the % (85%+ = the top step, light paper too), Skin
    number font and bar; "–" when not scored for this target. A note line under the list (`SimilarNoteText`) names
    the target, the position, the target's CA / PA, how many are kept of how many, what 100% means and which roles weighted it.
  - **Compare** (`HubCompare.cs`): up to 3 picks, global across tabs, by Index + Uid; slot 1 is the reference,
    Remove moves the others left. The picks stay when NFHub closes and on a tab or mode switch, are found again after
    a new list read, and go on another save. An overlay built once in Hub.Open's first build (Skin: `Th.Sheet`,
    opaque paper, never `SheetPaint`; Classic: a dark box with a gold edge); the list or page under it isn't touched.
    Closed by ‹ Back, Esc (after a number box and FILTERS, before the page), the top bar, a tab or mode switch, the
    lit tab and any click in the head that changes the list (1.0.1),
    FILTERS, Open page, FM's NFHUB button, NFHub's close and no player list; Hub.Tick's detach check counts it as
    open state. While it shows, the rows behind it ask FM nothing (`FetchVisibleRows`, `RoleCellsTick`).
    - Head: photo (face pack or initials, no FM picture), name, NEWGEN, age and foot, best positions (15+, up to 4),
      club and loan, nation, contract end, value. The value is FM's as a row or the player's page already got it
      (`CachedValueText`; the page's `TransferValueRange` answer is kept with `NoteValue`), "–" otherwise, repainted
      every second.
    - Rows: ABILITY (CA, PA, FM's PA (estimate), Growth, Like <first player> = the Similar % against slot 1, built at
      the position a Similar tab of theirs compares at, else their best; Best in N of K), TECHNICAL, GOALKEEPING (only with
      a keeper picked), MENTAL, PHYSICAL, HIDDEN, FEET, PERSONALITY (a fresh `Personality.Read`, else the snapshot).
    - Layout: heads and rows in one block (caption 190 + 3 × 250 px, plus 16 px for the scroll bar) in the middle of
      the screen; heads and rows start at the same left edge, so each value sits under its head. Skin CA / PA rows are
      30 px with the number lifted 4 px, so the value bar (centred by its width) sits under the digits, not through them.
    - Marks (`Similar.MarkBest`): a 2 px outline, no fill (Skin: the skin blue `MarkerEdge`; Classic: gold), on the
      best value(s) of a row, so the number keeps its colour (a filled Marker box made red numbers hard to read); at least 2 known values; every tied best;
      none when all are equal. Lower is better: Injury Proneness, Dirtiness, Controversy. Never marked: the
      tendencies (Eccentricity, Rushing Out, Punching), the feet, FM's PA, Like, Best in. Bright captions = slot 1's
      key set. Best in N of K: N = the key attributes the player is marked best in, K = the key attributes a row can mark (a
      Sweeper Keeper's Rushing Out is key but never marked).
    - No "As <role> (<pos>)" row (`CmpRoleRowOn` false; the plan had one). For a player FM rates itself (well
      scouted, a national team's pool) the player page shows FM's own gold number or range, and Compare can't tell
      which players those are without asking FM, so NFHub's blue number could disagree with the page. A dim note
      points to the pages. The code stays (RateBoth, only once the page's team check holds, with a note that FM's own
      number can differ) for a one-line switch back.
  - capa.log (capped like the other lines):
    - "NFHub similar: start from X (index n) at ST: tab 3 of 3 (men), filters Pos ST (15+), PA 167+, Foot any;
      compare slot 1 = X" / "all 8 tabs are in use - nothing changed (X)"
    - "NFHub similar: weights for X at ST from <roles> (in possession) + <role> (out of possession); heaviest
      Finishing 4.5, ... (36 attributes)", or "from NFHub's striker key attributes (role tables off on this FM version)"
    - "NFHub similar: X at ST: 2,310 of 98,123 players compared, 2,310 scored now, kept 200 (best 91%, 10th 84%,
      200th 63%); all compared p50 58% p90 74% p99 86%; query 2.1 ms; top 10: ..."
    - "NFHub similar: X (index n) isn't in the player list read now - chip shows (not found), sort back to PA" (the
      sort part only when the list was sorted by SIMILAR), "cleared (chip) - sort back to PA", "target cleared in N
      tabs (another save)"
    - "NFHub compare: added X (index n), 2 of 3" / "removed X, 1 of 3" / "full (3): X not added - compare opened"
    - "NFHub compare: opened (top bar | full) over the page | the list: names; like X -, 91%, 88%; no role numbers;
      best in 10 / 3 / 1 of 14 key attributes; values 3 of 3 known"
    - "NFHub compare: closed - <why>", "slot 2 lost after a new player list (X, index n)" / "3 of 3 picks found
      again after a new player list", "cleared (Clear button | another save)"
  - Smoke test (offline, outside the repo and the game): a .NET 10 console app compiles the shipped `Similar.cs`,
    `RoleModel.cs` and `RoleData.cs` (with stubs) and runs them over a TSV dump of a live save's 105,327 players: the
    attribute sets against Model, the role model check, speed, the look-alike lists of well-known players (strikers,
    wingers, a centre-back, a keeper, a midfielder), the gates and rules (a keeper compares 38 attributes, a player
    against themselves = 100%, a left-footed winger's foot chip, a page position kept, 2 + 1 roles, the striker fallback set, top 0 keeps
    all, the % rounding). 39 checks, all pass.
  - Unsure: the % scale (PerRaw 20) is a first guess. Read log line 4 (p50 / p90 / p99 and the top 10) for a
    striker, a keeper and a winger and tune PerRaw; with the cap, only the % text depends on it, not who is kept or
    the order. On the smoke test's save a star's best look-alike is 78-89% and the median of those compared 63-78%.
- **Risers and fallers (1.0.0, `src/History.cs`, `src/HubRisers.cs`).** FM keeps no usable CA history (History probe
  above), so NFHub keeps its own: a reading of every player's CA, about one per in-game month and save line, and
  `PlayerInfo.CaChg` = CA now − CA in an earlier reading of the same save. Game memory is only read; the only files
  written are NFHub's own in its history folder. History.cs has no Unity / FM code (the offline harness compiles it).
  - **Config:** `HubHistory` (true; false = nothing read, written or shown: state Off), `HubChangeMonths` (0; 0 / 1 / 3
    / 12, `AcceptableValueList`), `HubHistoryMonthlyRead` (false). Their SettingChanged handlers set History's statics;
    a list read takes Enabled and WindowMonths when it starts (EnsureIndex, main thread).
  - **Folders:** `<plugin>\history\c_<8 hex>\` per career; if the mod's folder can't be written,
    `%LOCALAPPDATA%\FM27CAPA\history` (logged without the path: it holds the Windows user name); neither: off for the
    launch (state NoFolder). A history folder deleted while FM runs is found or made again at the next list read (it
    used to fail every list until a restart). The updater and install.ps1 only replace the DLL, so the folder survives
    updates.
  - **career.bin** (LE): 'NFHC', u16 fmt 1, u32 career id, i64 updated (UTC ticks), u8 n ≤ 32, n × {i32 uid, u32 hash}
    = the 32 lowest-uid named newgens of the latest write (it rolls, so fill-ins who retire are followed). The folder
    is storage only; it never proves a file belongs to a save.
  - **A reading** `<yyyy>-<MM>_<fp8>.nfs`, one per in-game month and save line (fp8 = FNV-1a over the 32 newest named
    newgens' uid + hash, so a sibling branch's month gets its own file). LE: 0 'NFHS', 4 u16 fmt 1, 6 u8 body kind (0
    raw, 1 GZip), 7 u16 year, 9 u16 day of year (as FM's memory holds it, 1-based), 11 u8 date from (1 memory, 2 top
    bar), 12 i32 players, 16 i32 newgens, 20 i32 newest newgen's uid, 24 u32 game_plugin SizeOfImage, 28 u32 its
    TimeDateStamp, 32 i64 written (UTC ticks), 40 u8 m ≤ 32 + m × {i32 uid, u32 hash} (the tips), i32 body length, the
    body, then 'END1' + i32 players + u32 FNV-1a of the uncompressed body. Body: uids ascending as LEB128 deltas, then
    columns CA u8, PA i16, birth year u16, birth day u16, flags u8 (bit 0 newgen, bit 1 woman); the 16-bit columns as
    byte planes (low bytes, then high: about 11% smaller after GZip). Decode checks every value (CA 1-200, PA ±200,
    day 1-366 and a real date, flags, the newgen count, the checksum, a 13 B/player inflate cap). Damaged: renamed
    `.bad` once, logged once. Another fmt or body kind (another NFHub version), GZip missing at runtime, or locked:
    skipped and kept, never renamed. A file whose date isn't its name's month: `.bad`.
  - **Fingerprint** = FNV-1a 32 over the UTF-16LE chars of "First|Last|DobYear|DobDay" (never string.GetHashCode); a
    newgen without both names is left out. No names, paths or the Windows user name on disk or in capa.log
    (`History.Scrub` for exceptions: IO errors as type + HRESULT only).
  - **Career match:** for each `c_*\career.bin`, its newgens looked up in this list: same = present, still a newgen,
    same hash; different = someone else, or no newgen any more. Match: same ≥ max(6, ⌈0.75 × comparable⌉) and
    different ≤ 2; the most same wins. Then the folder's readings are checked (1.0.1, `OtherCareer`): if none is this
    line's and the nearest 4 all differ in more than 0.5% of the non-newgen players' birth dates (20 at least), it is
    another career's folder and the next match is tried. Measured on real files: 1.36% or more between two careers, 0
    within one. No match left: a folder with a reading that proves this line (tips + body, `OwnReadings`) is taken. A
    career.bin or reading that can't be opened (tried again after 0.1 s for career.bin) and no folder found another
    way: nothing is written for that list, never a second folder, and the next list tries again. None: a new folder at
    the first write. career.bin rolls along one save line only: when no reading of the folder is this list's line (an
    older save's or a branch's first write), the newgens it had are kept, and one that is there but can't be read is
    never written over. Works because FM hands newgen uids out
    from a counter: offline, 5,587 of 5,587 newgen uids shared by two saves of one database were other people. Not
    always: two careers in the user's folder share early newgens who are the same people (10-11 of the 32 lowest),
    which is how a list dated Nov 2024 took over another career's folder on 18 Dec 2026 (it was read while FM was still
    making another career, see the next point).
  - **The save's first day (1.0.1):** FM's memory holds it (`Addrs.Start`, `SaveStartAddr`, `ReadSaveStartAt`; the date
    the average ratings count from: day 0 on 13 Jul 2026 and day 586 in Feb 2028 of one career). While FM makes a game its
    date is before that day (30 Nov 2024 for a career from 13 Jul 2026). `ListRead.Start` carries it, read on the index
    thread with the date. A list dated a year or more before it (`LongBefore`), or less than that with no save on screen (no
    menu bar and no earlier list of this table: `FromSetUp`, `ListRead.OnScreen`): state NoDate (`WhySetUp`), no changes, nothing written. **Every reading dated
    before that day is left out** of everything after the career match (`LeaveOutSetUp`; never deleted; N8: before, only those a
    year or more before it). For a list that is itself from before that day (a save on screen before its first day, never seen)
    it is still the year rule. A new reading never takes a left-out file's name (`NewPath`: the next free number; two readings
    of one month with the same newest newgens have the same name). Retention also keeps the first month from that day on, and
    without a known first day neither retention deletes anything and no reading of the same month is replaced: the folder's first month can be the wrong reading's. ("Earlier list" also means one without an exact date, so a
    set-up list read while FM's date moved makes the next one count as "on screen": only the year rule holds then.) **Seen in the game (22 Dec 2026):** the value is the career's own (13 Jul 2026 for one, 9 Feb 2026 for one started in
    Norway), and FM's date can be less than a year before it during set-up (28 Nov 2025 at "Setting up league and cup
    competitions"), so the year rule alone was too weak for old readings (N8). For the list being read the year
    rule stays: should FM have a career that is on screen before its own first day, it isn't left without a list. Without this a set-up reading was the "since first seen" baseline for good:
    the newgens made after it (12,211 of the user's) never got a CHANGE number. Not known on an unknown FM build, unreadable,
    or more than 3 years after the list's date: as before. Not caught: a list read during set-up whose date already is
    the first day (never seen). capa.log: "mem: the save's first day is …", "history: 1 reading in c_… from before the
    save's first day (…) left out", "history: this list (…) is from before the save's first day (…)".
  - **Line check per file** (the proof a file belongs to this save line): (a) of its tips present in this list ≤ 2
    are someone else (a non-newgen now counts); (b) ≤ 2 tips are absent with a uid above this list's newest newgen
    (along one line the counter only grows); then, after decoding, (c) ≥ 50 uids are newgens on both sides and ≤ 2 of
    them have another birth date (absolute: a sibling branch with dozens of new people since the fork fails) and (d)
    birth-date mismatches among all shared uids ≤ 0.5%. (a)/(b) fail: skipped before decoding; (c)/(d): the next
    older candidate is tried. Skips are logged with their counts.
  - **Baseline** (`Candidates`), D = the list's exact in-game date: files that pass, dated ≥ 7 in-game days before D;
    files dated after D (a newer save, unsaved play) are never used and never touched. Window 0 (default, "since
    first seen"): the oldest (within its month the latest written). Window W: the newest dated on or before D − W
    months + 10 days, by date then written (a 1.0.0 review fix: by "written" first, an older save loaded later beat
    the newer reading of the same month; an abandoned branch's reading fails (a)/(b) against this list once either
    branch made new people); none that old: the younger ones oldest first, `OnlySince` ("none that old yet").
  - **Per player:** a value only for a uid > 0 that is once in the list and in the baseline with the same birth date
    and newgen flag; otherwise `PlayerInfo.NoChg` (short.MinValue, shown '–'). A uid twice in the list: '–' for every
    copy and left out of the file. Players gone since the baseline (retired, removed, staff now) are never fallers,
    only counted. CaChg is filled for every player at once at the end of BeforePublish (any problem: all stay NoChg).
  - **Tripwire:** against the newest same-line reading ≤ 62 days old: 2% or more of ≥ 100 matched players changed by
    25+ CA → state Misread, no changes, nothing written, p99 |dCA| logged (an FM update moved something?). Also runs
    with no baseline.
  - **Dating:** known builds: FM's memory date (`GameDateAddr()` on the main thread in EnsureIndex,
    `ReadGameDateAt` before and after the scan on the index thread; the same = exact, DateFrom 1). Snap.GameDay takes
    it when the top-bar date wasn't known yet (RereadIfNewMonth then compares with the read's own month). Unknown
    builds: FM's top-bar date (DateFrom 2) only when it was exact and unchanged for 10 s when the read started
    (`GameDate.FromFmSteady`) and is still the same after the scan (`GameDate.TopBarTicks`, published by every TickUi
    poll; a 1.0.0 review fix: a read during day processing was stamped with a date up to days old); otherwise no
    date. No exact date: state NoDate, nothing written. MainTick's catch-up read only with HubHistoryMonthlyRead.
  - **Write rules** (`WriteRule`): an exact date; a full read (not partial); ≥ 90% of the players of the newest
    same-line reading ≤ 45 days old; ≥ 100 newgens (`MinNewgens`; fewer: state FewNewgens, no baseline either); the
    tripwire passed; the save (Generation) unchanged up to the write. About one reading per month and line: a
    same-month reading of this line dated before D is replaced, only one whose body proved the line; the line's
    first reading is never replaced within its month (so "since first seen" stays put); a same-date or later reading
    of the month blocks the write. A same-month file that can't be verified now stays beside the new one, so a month
    can hold two files of one line. Atomic: `<name>.tmp` (FileShare.None, Flush(true)), then File.Move; `.tmp` files
    older than 10 minutes swept at the launch's first write. A partial read still shows changes.
  - **Retention** (after each write, counted from D: a 1.0.0 review fix - counted from the folder's newest month, an
    older save of the career had each reading deleted right after it was written): every month after D's month is
    kept (a later point of the career); of the months up to D's, the newest 36 and the folder's first month are kept;
    older readings go, never the one just written. HistInfo.Readings counts the readings still on disk. Only names
    `^\d{4}-\d{2}_[0-9a-f]{8}\.nfs$` are ever deleted. Known trade-off: retention is per folder, not per save line,
    so while a branch 36+ in-game months ahead of another is played, the other branch's months before that window go
    (the folder's first month stays); the older branch is safe while it is the one played. Nothing goes while the save's first
    day isn't known (1.0.1, N8; `AttrRetention` too).
  - **20 career folders** (`CapCareers`, after a new folder's first write): the folders whose career.bin `updated`
    is oldest go, never the current one; a career.bin that is there but can't be read (another NFHub version,
    damaged) is skipped and kept (review fix: it ranked as the oldest and was deleted first); a folder without one
    ranks by its newest file; too few left to remove: logged, over the cap. `RemoveCareer` deletes only NFHub's own
    files, then the folder if empty.
  - **Sizes** (in game, FM's runtime, GZip Fastest: about 3.9 B a player): 413 KB a reading for 106,862 players,
    so about 0.7 MB for a 180k-player database. The offline harness (.NET 10) compresses worse: 4.8 B a player, 519 KB for 105k and 839 KB for 180k (raw without
    GZip about 1.6 MB); encode 11 ms, decode 6 ms for 180k. About 37 readings per save line: 15-26 MB at 105k-180k;
    an older branch of the same career and months after D add to that; at most 20 saves. BeforePublish about 25 ms
    and the write about 30 ms for 171k players (offline). (Before 14 Dec this said 519 KB / 4.8 B - the harness
    figure, not the game's.)
  - **Threading:** no new thread. BeforePublish (own try/catch) on the "FM27CAPA-index" thread after the half-list
    check and before `_snap = new Snap`: career match, headers (512 bytes each), baseline decode, CaChg; it returns a
    HistInfo that travels on the Snap (`MemReader.Hist`, null like All). AfterPublish (own try/catch) after the "index
    built" log: the write, career.bin, CapCareers, Retention, then Readings / Saved / SaveWhy (the UI re-reads them;
    `_indexBuilding` stays set meanwhile). An exception there turns writes off for the launch, never "mem: index
    failed". History logs only through `MemReader.Q`. Main thread: `History.MainTick` from Game.Tick after
    GameDate.TickUi (every 5 s: FM's memory date against its top-bar date once per list; with HubHistoryMonthlyRead a
    read at the month turn - the date still for 10 s, at most every 10 minutes, not in the first minute after a save
    change - and the unknown-build catch-up), `History.ResetSession` from GameRefs.NoteSession.
  - **UI** (HubRisers.cs, built once; renders change text / colour / display only, every text through Th.G):
    `Filters.ChangeDir` (0 off, 1 Show, 2 Risers, 3 Fallers) and `ChangeMin` (1-50); FilterSig adds "dir.min" only
    when on. The CHANGE cell: "+6", "-3" (an ASCII "-": the skin's number font isn't proven to have U+2212, and a
    dropped glyph would show a fall of 3 as "3"), "0", "–", coloured through Th.Hex (+5 and up #4CD68A, +1..+4
    #A8DE6E, 0 and '–' Dim, −1..−4 #F0A04B, −5 and down #E06C5A), so light paper, dark paper and Classic follow.
    Sort CaChange: '–' last both ways; Risers high-first, Fallers low-first. When CA change goes off the sort goes
    back through `ChgOffSort` (SIMILAR while a target is set, else ROLE while a role is picked, else the mode's own);
    while Risers or Fallers is on, `RoleOffSort` / `SimOffSort` go back to CHANGE (`SortBack`: Fallers low-first; a
    review fix). The chip: "Risers since 11 Jul 2027", "Fallers −3 since …", "CA change since …", or " (waits for an
    earlier reading)" / " (waits for FM's date)" / " (waits: CA history is off)" / " (waits: see the note)" by state (the
    last one also for a list read while FM made the game, 1.0.1)
    (ListTitle cuts " (waits"). A note line under the headers (NoWrap, ellipsis) with Read again; FILTERS → BASICS:
    Off / Show / Risers / Fallers, "by at least", a readings note (re-read whenever Saved, Readings, a read or a
    refusal changes) and Read again. Presets Risers, Fallers, Young risers (21 and under), Fading veterans (29+, CA
    120+) in FILTERS → BASICS → PRESETS only. The player page: "+6 since Jul 2027" (11 px) beside CURRENT ABILITY, hidden for a
    page from an older list (since the live page, 1.0.0: to the CA the page shows, see Player detail). Compare: a
    "CA change since Jul 2027" row after Growth, marks on.
  - **Read again:** one handler (`ReadAgainClick`) for the top bar (after the match count, hidden without a list),
    the note line and FILTERS: `MemReader.ForceReread("Read again pressed", 20, out refused)` (the automatic reads keep
    120 s). A manual read is a normal list read, so it may keep a reading. The status line keeps its pre-1.0.0 text:
    a 76 px capped label after the top-bar button says "read today", "read 11 Sep" (no year: the status line under it
    has it; "≈" with only NFHub's estimate), "read 5 min ago", "reading…", or after a refusal "again in 8 s" counting down every 0.3 s status refresh until Read again works (first in-game run showed it frozen), or "already reading" for 6 s (review
    fix: "· list read …" and the refusal in the NoWrap status line pushed the top bar 50-90 px, with a refusal about
    250 px, past a 1,920 px screen).
  - **Columns** (`SyncOptionalColumns`, see Similar's Columns above; Skin room 1,842 px):

    | Extra columns shown | PLAYING TIME | CLUB | Sum |
    |---|---|---|---|
    | none | shown | 260 | 1,774 |
    | SIMILAR | shown | 252 | 1,838 |
    | CHANGE | shown | 252 | 1,838 |
    | ROLE | shown | 260 | 1,910 (over, as since 0.10.23) |
    | ROLE + SIMILAR | hidden | 252 | 1,784 |
    | CHANGE + SIMILAR | hidden | 252 | 1,720 |
    | CHANGE + ROLE | hidden | 252 | 1,784 |
    | all three | hidden | 230 | 1,834 |

  - **capa.log** (numbers, dates, hashes and file names only):
    - "history: list date 2027-09-11 from FM's memory (the same before and after the read)" / "from FM's top bar" (+
      " - the read ended early (partial): changes shown, nothing written") / "history: no exact in-game date for this
      list - no changes, nothing written" / "history: FM's top-bar date changed during the read - no exact date for
      this list"
    - "history: career c_1a2b3c4d (lowest newgens: 31 same, 0 different of 32 kept)" / "no career folder matches this
      save (3 checked) - a new one is made at the first reading written"; "history: 7 readings in c_1a2b3c4d: 4 usable,
      1 dated after this list, 1 another save line (tips up to 9 different or newer), 1 too recent (under 7 days)"
    - "history: baseline 2027-07-11 (since first seen | window 3 months[, none that old: the oldest]): 101,203 in
      both, 21,345 up, 9,876 down, 3,210 not in it, 2,950 gone since, 0 date-of-birth mismatches, newgen check 18,402
      shared / 0 different; 23 ms" / "no earlier reading of this save line at least 7 days older than this list - no
      changes yet" / "skipped 2027-08_ab12cd34.nfs - another save line (newgens: …)"
    - "history: wrote c_1a2b3c4d/2027-09_9f8e7d6c.nfs - 106,862 players, 413 KB, 31 ms (replaces 1 earlier reading of
      this month)" / "history: not written - partial read | 88% of the last reading's players (…) | same date already
      kept | a later reading of this month is kept | the first reading of this save is kept for its month | tripwire
      (p99 |dCA| 31) | …"
    - "history: the changes look wrong - … (p99 |dCA| 31): no changes, nothing written (FM update?)", "history: 87
      newgens - too few to tell this save apart from others", "history: removed 3 old files (36-month rule)",
      "history: removed 1 save history written longest ago (20-folder rule)[; 1 folder with a career.bin NFHub can't
      read now kept]", "history: new career folder c_…", "… is damaged (…) - renamed .bad", "… is another NFHub
      version's reading - skipped, kept on disk", "history: GZip isn't available (…) - readings are written
      uncompressed this launch", "history: using the local app-data folder (the mod's folder can't be written)",
      "history: off for this launch - …", "history: the history folder is gone - made again", "history: writes off
      for this launch - IOException 0x…"
    - MainTick: "history: FM's memory date 2027-10-02 = top-bar date 2027-10-02" (or "differs from its top-bar date …
      by 1 day": then the memory day's base is 0 - fix `ReadGameDateAt` / `History.ToDate`)
    - UI: "NFHub ca change: shown, since 2027-07-11 (list 2027-10-02, window 0): … up, … down, … the same, … without a
      value" / "shown, no changes yet (NoEarlier) - …"; "mem: reading the player list again - Read again pressed",
      "mem: Read again refused - the list was read 12 s ago - try again in 8 s"
  - **Tests** (offline, outside the repo and the game): `histtest`, a .NET 10 console app that compiles the shipped
    History.cs with small stubs and checks the hooks in MemIndex / MemReader / RoleLive / Plugin / Game / GameRefs /
    build.sh as source text, over two player dumps of one database (this user's save, 105,327 players after deduping
    by index, and another save's 180,033): the format (round trip, every truncation, damage, other versions, day
    366), the two saves never matching, exact changes after 10% gone / 5% new / CA changes, forged sibling lines,
    births 2040-2060, the window, retention and the 20-folder rule, the tripwire, raw bodies, folder fallback, write
    rules, Read again / MainTick, capa.log privacy, plus the review fixes (an older branch's readings kept, unreadable
    career.bin kept, a deleted folder made again, window 1 by date and the abandoned-branch case) and the line-check
    limits (2 vs 3 tips someone else, a tip no newgen any more, 2 vs 3 career newgens, 0.4% vs 0.6% birth dates, 42
    shared newgens, another birth date, a uid twice, a file in the wrong month). 162 checks for the CA readings;
    with the attribute readings (see "Attribute changes" below) 278, all pass. `mutate.js` plants 33 deliberate bugs
    in a copy of History.cs (window, tripwire, line checks, career match, retention, the 20-folder rule, write rules,
    other versions, Saved); every one makes the harness fail.
  - **Unsure until the first in-game runs:** the memory date's day-of-year base (the MainTick line above); GZip on
    FM's .NET 6 runtime (falls back to raw, logged once); the hooks have only been compiled and checked as text; the
    unknown-build top-bar dating can't be tested offline; nobody has seen the CHANGE column, the notes, the chip, the
    page label, the Compare row or the top bar's Read again note in Skin light, Skin dark or Classic.
- **Attribute changes (1.0.0, `src/History.cs`, `src/HubRisers.cs`, `src/HubDetail.cs`).** The user's 14 Dec
  choices: storage option A (one attribute reading per save line, the .nfs untouched) and UI option 1 ('+2' / '-1'
  after each value on NFHub's player page while "Changes" is on), both clicks (a "Changes" chip and the CA change
  label), players 28+ only after the click, Compare later. Game memory is only read (the values come from the list's
  `p.Rec.Attrs` snapshot; the player page's marks, since the live page, from the value it shows: `AttrChangeShown`);
  the only files written are NFHub's own .nfa files in the career folder.
  - **Why a new file and not .nfs format 2:** `History.Fmt` is also career.bin's format (ReadCareer / CareerBytes):
    bumping it makes every career.bin unreadable, MatchCareer opens new folders and the CA history is cut off. A spare
    .nfs flag bit is no good either: this build's and older builds' Decode reject unknown bits and rename the file
    `.bad`. So the .nfs stays format 1 byte for byte (the harness compares it with the encoder from before, 180k /
    105k / 60k players, raw and GZip) and an older NFHub after a rollback keeps its whole CA history: its `*.nfs`
    glob and MonthName regex never see an .nfa.
  - **The file** `<yyyy>-<MM>_<fp8>.nfa` in the same `c_<8 hex>` folder: the .nfs header byte for byte but magic
    'NFHA' and u16 `AttrFmt` 1 at 4 (its own constant, never Fmt); body kind 0 raw / 1 GZip Fastest. Body: the fmt-1
    body of its own players (uids LEB128 deltas, CA, PA planes, birth year / day planes, flags), then 54 planes of RAW
    1-100 bytes, attribute-major in `MemReader.AttrOrder` order (8 + 54 = 62 bytes a player after the uids). The same
    'END1' trailer and FNV-1a over the whole uncompressed body; atomic tmp + move. Raw, not 1-20: about 26-30% more
    on a file that exists once per save, but it stays right if `Display()` ever changes. Decode checks a 62 × n tail,
    an inflate cap of n × 67 + 64 and every attribute 1-100; damaged → `.bad`; another AttrFmt or body kind → another
    NFHub version's (skipped, kept). No names: ids, CA, PA, birth dates, flags and attributes only.
  - **Baseline:** its own, picked like the CA one (`Candidates`: ≥ 7 in-game days before the list, the same window
    rules, `HubChangeMonths`) from the .nfa files only, with the same line check (CheckTips + CheckBody) and the same
    per-player rule as Deltas (uid once, same birth date, same newgen flag). Only the chosen file is inflated. Its date
    is `HistInfo.AttrBaseDate`, which can differ from the CA BaseDate (a save whose .nfs readings started before its
    first .nfa, as with the development builds before attribute readings), so every caption names its own date.
  - **Index thread** (`BeforePublish` = the old body as `BeforePublishCa`, then `Attributes` for CA states Changes or
    NoEarlier with an exact date; own try/catch): `AttrDeltas` fills one shared player-major `byte[] HistInfo.AttrThen`
    (rows × 54) and `AttrRowUid`; after a generation check every `PlayerInfo.AttrRow` / `AttrUp` / `AttrDown` is set
    at once. Any failure: every row back to -1, `AttrState` Failed, CA untouched. The UI only does O(1) lookups:
    `History.AttrThen(p, k)` / `AttrChange(p, k)` (Display(now) − Display(then), so the mark always agrees with the
    number beside it; with the stale-page guard `ReferenceEquals(MemReader.ByIndex(p.Index), p)`), `HistInfo.AttrThenRaw`.
    `AttrUp` / `AttrDown` count all 54 (goalkeeping and hidden ones too), not the page's counts.
  - **Write rule** (`AttrWriteRule`, the .nfs gates: an exact date, a full read, ≥ 100 newgens, the tripwire passed,
    the 90% rule against .nfs and .nfa readings ≤ 45 days old, HubHistory on): window 0 writes only when the save line
    has no proven .nfa dated up to D - so normally ONE per save line, written at the first list read after the update
    (save load, Read again or a new month) even when the .nfs isn't ("same date already kept"). Window W > 0: also one
    per month; a later same-month reading replaces an earlier one whose body proved the line, never the line's first.
    Written in AfterPublish after the .nfs (`WriteCa`, then `WriteAttr`, each with its own try/catch;
    `_attrWritesOff` only stops the .nfa). Review fix (14 Dec): the line's first .nfa up to D (`w.AttrFirstFile`) is
    found before the partial / 90% gates; before, a partial or under-90% read set `HistInfo.AttrFirst` to null and the
    page said "No attribute reading of this save yet" although one was kept.
  - **Retention** (`AttrRetention`, after an .nfa write): kept are every .nfa dated after D (another branch), the
    folder's first month, this line's first one, the baseline in use and with W > 0 the newest W + 2 months up to D.
    Of the rest only files whose body proved THIS line are deleted (at W = 0 the other .nfa files up to D are other
    save lines' baselines). The 36-month CA rule globs only `*.nfs` and never removes an .nfa. RemoveCareer,
    NewestWrite (so CapCareers), SweepTmp and Quarantine know the .nfa name. After switching `HubChangeMonths` from
    W > 0 back to 0, the extra monthly files stay until the next .nfa write (rare at W = 0).
  - **HistInfo:** `AttrState` (Changes, NoEarlier, Failed, or the CA part's Off / NoFolder / NoDate / FewNewgens /
    Misread / SaveChanged), `AttrWhy`, `AttrBaseDate`, `AttrOnlySince`, `AttrFirst`, `AttrSaved` / `AttrSaveWhy`, the
    counts (AttrInBoth, AttrChanged, AttrNotInBase, AttrDobMismatch, AttrGone), `HasAttrChanges`. AttrFirst, AttrWhy
    and AttrSaved change after publish (WriteAttr): the UI reads them on every paint. When this list's own reading is
    to be the first, AttrFirst is its date before the write and taken back if the write doesn't happen. So on a save
    with only fmt-1 readings, the first read with this build already says "Attribute changes show from <D + 7>
    (first attribute reading <D>) - press Read again or open NFHub then."; "No attribute reading of this save yet:
    NFHub keeps one from the next list read; …" shows only while no .nfa of the line is kept and this list's own isn't
    written either: a partial or under-90% read, another save loaded meanwhile, too few players with attributes, or a
    failed write. (Without an exact date the attribute part doesn't run: AttrState is NoDate with the CA part's note.)
    `HistInfo.Serial` (a number per HistInfo) is what the UI's statics keep (review fix: statics that held a HistInfo
    kept an old list's 6-10 MB of AttrThen alive for the session).
  - **The page** (HubRisers.cs "the player page: attribute changes", HubDetail.cs): the heading row is "ATTRIBUTES"
    (fixed text, FontStrong), the "Changes" chip, the dim "no marks" words, then the mode words (`_dAttrMode`: "(now
    → at PA)" / "(now, change since 14 Jan 2027)" / hidden past growing age and while Changes shows no marks).
    Everything that changes with the mode comes after the chip, so the chip never moves when it is clicked (14 Dec in
    game: the heading lost "(now → at PA)" before the chip, the chip jumped 45 px left and a 2nd click missed). The
    chip is built once (`Btn` + `PaintChip`: Th.Chip in Skin, the gold box in Classic), "Changes since
    Jan 2027" (the attribute baseline's month) or "Changes"; dimmed (opacity 0.45) when this page can show no marks
    (no baseline, the player has no then-row, or the page is from an older list), still clickable. The choice is a
    static (`_attrChg`): it stays through the page arrows, Back and tabs; it isn't reset by another save. The CA change
    label ("-12 since Jul 2026") sits in a see-through Button (`HeadTile`'s 5-argument form); its click only turns
    Changes on. While on: a 30 px slot after each value with "+2" / "-1" (ASCII, 12 px bold; nothing for 0) in Th.Hex
    colours (+1 #A8DE6E, +2 and up #4CD68A, -1 #F0A04B, -2 and down #E06C5A); the PA arrows are hidden (same slot);
    the hidden line gets " (+1)", the feet "L 12 (+1) · R 17"; the mode words "(now, change since 14 Jan 2027)"; the note "n up, m down, k the same since <date> (NFHub's own readings). The mark after a value is its
    change on FM's 1-20 scale." (+ "Click Changes again for the arrows to PA." under 28). The counts cover only what
    the page shows: the player's columns (a keeper's own), the 5 hidden attributes and both feet, each once. A row is
    150 + 26 + 6 + 30 = 212 px of the column's fixed 250, so the columns and ROLES keep their widths.
  - **No marks:** a few dim words beside the chip ("not yet - see the note below", "none for this player…", "not in
    the list read again") and the full reason in the note (`AttrNoMarks`; History's NoEarlier sentence as it is, every
    other reason as "Attribute changes: <why>." - a review fix: "NFHub can't write its history folder" ran into the
    next sentence). Review fix (14 Dec): with Changes OFF too, a dimmed chip gets its words and the note's last line
    says why (the user's "chip dimmed + note saying when changes will show"; it used to say nothing until a click).
  - **Repaint:** `AttrChangesTick` (from DetailTick) compares `AttrSigNow` - HistInfo.Serial, AttrState, AttrFirst
    ticks, AttrSaved, whether the page is from the current list, on / off, the player - and draws the page again when
    it changes (the note moves from "show from …" to marks after a later read; a Read again with the page open hid
    marks and the CA label: "open the player again from the list" - since the live page, `SwapStalePage` moves the
    page to his new entry and they come back; for a player not found at his place (index and unique id) in the new
    list, the chip says "not in the list read again" and the note "Attribute changes: he wasn't found in the player
    list read since this page was opened."). The signature is saved first in RenderDetailBody, so an error can't
    redraw every frame; CloseDetail clears it.
  - **Sizes and times** (.nfa; harness on .NET 10, GZip Fastest): 105,327 players 5,260 KB (51 B a player), encode
    46 ms, decode 23 ms, list read to publish with the baseline 78 ms, AttrThen 5.4 MB kept; 180,033 players 9,288 KB,
    93 / 46 / 152 ms, 9.3 MB. .NET 10 compresses worse than FM's runtime (the .nfs: 4.8 B a player there, 3.9 B in
    game), and node's zlib level 1 (which matches FM's within 0.05%) gives about 3.9 MB / 7.0 MB, about 0.6 MB for a
    16k-player database. One file per save line at W = 0; worst case 20 careers × 7 MB. At W = 3 (first + 5 months)
    about 23 / 42 MB per career (105k / 180k). The first in-game "history: wrote … .nfa - …" line will confirm.
  - **capa.log** (dates and counts only): "history: N attribute readings in c_…: u usable, a dated after this list, o
    another save line, r too recent (under 7 days)", "history: attribute baseline 2027-07-11 (since first seen) -
    60,100 players, 3,128 with a change; … not in it, … gone since, … date-of-birth mismatches; 40 ms" / "no attribute
    reading of this save line at least 7 days older than this list - no attribute changes yet", "history: wrote
    c_…/2027-07_….nfa - 60,100 players, 3,128 KB, 51 ms[; n players without attributes left out]" / "attribute reading
    not written - <why>", "removed n old attribute readings (kept: the first, …)", "attribute writes off for this
    launch - …", "attribute changes failed for this list - …"; UI: "NFHub attribute changes: on (Changes chip | CA
    change label[, was already]) - since … / no attribute baseline (NoEarlier)", "NFHub attribute changes: marks shown,
    since … - this page n up, m down, k the same" (at most 30 lines a session).
  - **Tests:** histtest sections 16-23 (the .nfs bytes as before, .nfa round trip and damage, one per save line even
    when the .nfs isn't written - the user's case: a fmt-1-only career gets one .nfa at the next read -, exact
    then-values for 161,967 matched players of 180k, another career's or line's .nfa never used or touched, retention
    at W 0 / 1 / 3, failures and the CA part's states, a rollback to the build before), plus the 14 Dec review checks:
    a partial and an under-90% read 3 days after the first .nfa name it in the note; an older save loaded at W 1 keeps
    the later readings; another save's earlier .nfa doesn't cost the line its first; at W 0 an older save of the line
    writes its own .nfa; another save loaded between the CA and the attribute part (`History.BeforeAttrForTests`, null
    in the game) leaves no rows and writes nothing. 278 checks, all pass. Six planted bugs (the storage-1 fix undone
    for the partial and the 90% gate, the "dated after D", "line's first" and "dated up to D" guards removed, the
    attribute generation check removed) each make it fail.
  - **Open in-game checks:** the first "wrote … .nfa" line (size and time on FM's runtime); the dimmed chip with its
    words and note on the live save, then marks after a Read again 7+ in-game days later; the chip as Th.Chip / gold
    box and its 0.45 dimming, and the mark colours (light green on light paper) in Skin dark, Skin light and Classic;
    the heading row about 5 px taller with the chip; the CA tile's height and no hover / press paint on its
    see-through button; Read again with a page open.
- **Intake radar (1.0.0, `src/HubIntake.cs`, `src/History.cs`).** The 15 Dec idea "after youth intake day, the top bar
  says '214 new youth players since 1 Mar, best PA 171: name (club)'. One click opens them as a tab, best PA first, and it
  works for rival leagues too" - the user: "add this". Picks: "Top bar, short line (Recommended)" and "Last month's reading
  (Recommended)".
  - **The anchor** (`History.IntakeAnchor`, on the index thread in `BeforePublishCa`, only when `ctx.Gen == MemReader.Generation`):
    among this save line's readings (LineOk) dated strictly before the list with `MaxNewgenUid > 0`, the newest one dated
    before the first of the list's month - or the line's first reading (kept for its month by `WriteRule`). So a same-month
    re-read (which replaces that month's reading) never moves it, and the date holds all month (unless an older save of
    this career, dated after the anchor and before this month, is read meanwhile: its reading replaces the anchor or is
    newer than it). The line's first reading is found as
    WriteRule finds it (oldest first, body-checked). The anchor's body is loaded
    (`LoadBody`): one whose body is damaged (renamed .bad) or another save line's is passed over for the next older one,
    the same on every read; one that can't be read now (GZip missing, locked) counts by its header. `HistInfo.IntakeSince` /
    `IntakeUid` (its newest newgen's unique id) / `IntakeKnown` (its own players with a higher unique id, sorted; usually
    none); `IntakeWhy` says why there is none (`WhyIntakeNone`, or the history's own `Why`). Readings are never partial;
    the current list can be (`Partial`).
  - **New youth** (`Hub.IntakeKeep`): unique id above `IntakeUid`, not in `IntakeKnown`, (newgen bit, person +0x18 &
    0x08, or made in this FM session, 0 at uid +0x10) and, since 1.0.1, 16 or younger on the list's date
    (`IntakeAgeMax`; birth date unknown: only when made in this FM session). `IntakeMade` is the rule without the age. FM's newgen unique ids only grow along a save line. Whether FM
    sets the newgen bit on players it makes during the session isn't proven, hence the `||`; and since a reading's
    `MaxNewgenUid` counts bit players only, `IntakeKnown` keeps a reading taken after such an intake (same session) from
    counting those players again later (review 15 Dec). The capa.log line "NFHub intake radar: N new youth (16 or
    younger) since …, best PA …; new newgens of any age: M - a with the newgen bit, b made in this FM session (c of
    them with the bit); ages up to 16: …" tells (numbers only; the bands count all M). Not everything above the floor
    is youth: the December 2026 logs had 80 (73 aged 22 or older) and 595 (436 aged 22 or older) new newgens, none 16
    or younger, with no intake. Hence the age limit. History's own line counts bit players of both genders; the UI's counts the shown MEN / WOMEN / ALL.
  - **The filter:** `Filters.Intake` (players and CLUB; Requery takes `IntakeNow()`, nobody without an anchor), chip "New
    youth since 13 Jul 2026" or "New youth (waits …)", FILTERS › BASICS switch beside Newgens only (CA CHANGE · YOUTH; its note behind "?"), preset
    **New youth** (FILTERS only, best PA first). Saved as `intake=1` (`yes` / `true` read too; `SavedText`; RecSig and
    FilterSig add a mark only when on, so older presets and tabs keep their signatures). No date or unique id is saved:
    the rule is, so a saved tab follows the current anchor.
  - **The top bar:** a Button (`Th.Link`, NoWrap, ellipsis, max 340 px) in the counts column between the status and the
    update note. `IntakeNoteTick` (from `UpdateStatus`) counts once per list, history serial and MEN / WOMEN / ALL. Shown
    while the count is above 0, the read is whole and, for the shown MEN / WOMEN / ALL, the anchor moved or the count
    grew, or the best player (unique id, PA) differs, since it was last opened (`_intakeSeen`, by gender and anchor,
    memory only; the best player catches a replayed intake with the same or a smaller count). Opened = the line clicked and its
    list shown, or the radar's own whole list in front (PLAYERS with only New youth on; a league-, club- or CLUB-narrowed
    New youth list doesn't count). Click: to an open radar tab of that gender (a hidden tab's gender resolved as
    LoadTabState does), else `NewTab` with New youth, PA sort and the shown gender (tab name "New youth"); with 8 tabs it
    says so for 6 s and the line stays (review round 2: a refused click isn't "opened"). The best player's name is shown only there, never in capa.log or on
    disk.
  - **Tests:** histtest section 25 (first load, same date, same month, next month, same-month replacement, the month
    after, an older save, partial, no date, off, another save meanwhile, tripwire, too few newgens, another career,
    players without the bit in the anchor, a damaged anchor, both also beyond the tripwire's 62 days, a sibling line's
    reading older than the line's first, an older save of the anchor's month) - 309 all pass, and two broken copies of IntakeAnchor (no body check;
    the first reading by header only) each fail their cases; savedtest 1347 all pass (the intake key, a
    bad value, kept with free agents).
- **Projected attributes in FM's own panel (1.0.0, `src/ProfileAttrs.cs`, `src/ProfileBadge.cs`,
  `src/Projection.cs`).** The user's 14 Dec choice (option A, "12 ›17"): after a click on NFHub's PA tile on FM's
  player profile, each row of FM's attribute panel gets a small "›17" right after FM's number: where the attribute
  could be at PA, in the colour FM gives that number on the same panel (see "The label"). Rows that don't grow get an empty slot of the same width, so FM's
  numbers stay in one line. FM's own number (`#badge-text`), its element, font and style are never touched.
  - **On / off:** config `PaTileClick` (General, `Panel` | `Popup`, default Panel). Panel: the tile click (and
    Ctrl+F6) switches the numbers; Popup: the pop-up of before. The on state stays while the user steps through
    players with FM's prev / next; it goes off on a new save (`pd.Session` changes), an FM restart, or PaTileClick =
    Popup. Only the profile's Overview panel (not the hover card or the Training screen); on the Personal, Contract and Transfer
    pages, which have no such panel, the click opens the pop-up (1.0.1, N4).
  - **The numbers:** `Model.Inputs(pd)` / `EnsureInputs` / `ProjectAttr(rv, g, w)` hold the pop-up's maths
    (unchanged, default `Math.Round`), so panel and pop-up agree: FM's BestPositionShortString, else
    NaturalPositionShortString (`GroupFor`), and FM's Age. The panel waits up to 2.5 s for FM's answer after the
    click or a new player. NFHub's own player page uses `GroupFromRatings` and `GameDate.AgeOf`, so for a versatile
    player its arrows can differ.
  - **FM's rows** (UI dumps of 30 Nov and 5 Dec; checked again on FM's 9 Dec build with three 14 Dec dumps - a
    scouted player of another club with ranges '11-17', an own goalkeeper and an own outfielder: same structure, all 47
    row labels known to `Model.AllAttributes`, number group 28 px (45-48 px with a range or the training arrow),
    smallest name-to-number gap 78 px on 'Rushing Out (Tendency)', so the ~35 px slot fits):
    `#PlayerAttributesBlock` > … > [BindableSwitchElement `.attributes-row-number-key` | `-preference` | `-oop`
    variants] > `#non-clickable-attributes_row` | `#clickable-attributes_row` `.attributes-row-number` > [VisualElement >
    SIText `#text` 'Crossing'] + [the number group, last child, `.row-direction-normal`: SIImage (training arrow) >
    BindingRemapper > … > SIText `#badge-text`]. The keeper panel is `#IsGoalkeeper` > `#Goalkeeper` / `#Outfielder`
    (only the active case built). FM's 14 Dec staff panel moved to `#container` > `#attribute-name` +
    `#adjectives-badge`, so the search is from the name up: `#text` or `#attribute-name` → the nearest ancestor (7
    levels) named `*attributes_row` or `container`, or with an `attributes-row-number*` class, at most 48 px high; the
    number is `#badge-text`, else `#attribute-value` (`#value-text`, FM's Goalkeeper / Outfield rating, is skipped);
    the number group is the row's child that holds it. Scope: `#PlayerAttributesBlock` under `ProfileBadge.FindPanel`
    only, never MainRoot. A number group laid out as a column: nothing painted, logged.
  - **The label** `capa-atpa`: the last child of FM's number group, in its flow; width round(2.1 × size + 4), 4 px
    left margin, size 0.75 × FM's `#badge-text` size (13 px if unknown, never under 10; the skin's 17 → 13), bold,
    NoWrap, ignores the mouse. Colour (`ColourOf`): FM's own colour for that number, read from FM's `#badge-text`
    of this pass's rows (exact numbers only) - the same value if FM shows it, else the colour of FM's nearest numbers
    below and above if they have one (FM's colours go in steps, each colour one unbroken run of values - true for the Jonukas profiles and the built-in one - so this holds wherever FM's steps are), else a number
    of the same band of the skin's colour profile (`Th.FmAttrBand`), else the profile's colour as written (`Th.FmOwnAttr`, `BandText`: not
    lifted; the profile is read once in Classic too - HubLook changes only NFHub's look, the skin colours FM's
    numbers either way). So "›12" matches FM's "12" on any paper and in Classic, the key / preferable marker strokes
    included. Not `Th.FmStaffAttr`: that is NFHub's own pages' colour (the profile's 15 #920000 is lifted to #BC625D
    on dark paper; NFHub's 4 steps in Classic). The first development build used it, and on the marker strokes swapped to
    FM's white ink below 2:1 against guessed light tints (#E8C531 / #6E9FD3); the real strokes are dark and
    see-through, so "›12" came out white beside FM's yellow "10" (14 Dec in game) - both removed. Logged once per
    person (6 at most): "label colours from FM's own numbers - e values exact, w between two of one colour, b by band, p from the skin profile; FM
    shows 15=#920000 12=#FCD110 …".
  - **Guards, every 0.25 s pass** (ProfileBadge.Step, main thread, never in FM's callbacks, own try/catch with
    `Log.ErrOnce`): identity - FM's numbers against the memory values, ≥ 6 rows compared and 3 of 4 agree within 1 (a
    scouting range a-b agrees in [a - 1, b + 1]); with 6+ masked rows the few exact ones must fit and the rows must be
    shown 1 s and unchanged 0.5 s; a disagreement must last 3 passes. A new player: everything blanked in that pass,
    painted from the next. Room - the smallest gap between a name's natural width (`MeasureTextSize`) and FM's number
    group must keep 4 px with the slot in (the slot counted only while the label isn't laid out, so it doesn't
    flicker). NFHub open: nothing done (a player first seen then counts as new once NFHub closes - review fix). A
    profile whose person is unknown: all labels hidden. FM's rows there but none laid out for 2 s (a collapsed block,
    another tab over it): "Attributes not shown" (review fix: "…" for ever).
  - **No elements kept:** labels are found by name in FM's rows each pass; only the `IntPtr`s of painted panels
    (`_dirty`) are kept, so a second `#PlayerReport` is swept too and "off" costs nothing. Review fixes: the set is
    cleared only at 1,024 (it was 16, which could forget a live panel with numbers on it); `ProfileBadge.QuickLook`
    checks the profile's person every 0.05 s while numbers are painted and hides them at once on another person (FM's
    prev / next rebinds the rows in place; before, the old numbers sat on the new player's rows for up to 0.25 s).
  - **The tile:** while on, the PA tile's frame turns gold and its caption says the state: gold "ATTRIBUTES AT PA:
    ON", grey "ATTRIBUTES AT PA: …", amber "No growth (age 31)", "PA not above CA", "Too little growth", "Unknown to
    NFHub", "FM's numbers differ", "Window too narrow", "Attributes not shown", "Panel not readable". Review fix: the
    badge is anchored on the right with an auto width, so each caption's own width moved the NFHUB button and the CA
    tile sideways on every step; now the captions are short and the tile keeps the width it had when switched on
    (at least 138 px, `LockPaWidth`), with "…" past it.
  - **capa.log** (person ids and counts, no names; capped): "projection in profile: on / off (PA tile | PaTileClick =
    Popup | another save loaded)", one line per person and state ("projection in profile: <id> Shown: found n rows
    (names …), number groups m, badge font 17px -> label 13px, slot 31px; row #…, number #badge-text, group Row,
    marked rows k (…); FM/memory agree x/y, hidden by FM h, unknown u; age a, 'ST' = striker, g of n rows grow,
    smallest gap px"), no room, unknown row labels, no `#PlayerAttributesBlock`, rows not laid out, no rows found (a
    few of FM's numbers and known attribute names with their parents), where the label colours came from.
  - **Open in-game checks:** the first "projection in profile: <id> …" line decides the selectors (Unreadable, "no
    #PlayerAttributesBlock" or "number group is a column" → a Ctrl+F8 dump of a player's Overview, only with the
    user's OK and never while an anti-cheat game runs); a young outfield player with PA well above CA on dark and light paper;
    one of the user's own players (training arrow in the number group); a keeper (tightest rows, "Rushing Out
    (Tendency)"); a poorly scouted player (ranges / masks); a 28+ player and one with PA not above CA; stepping with
    FM's prev / next (no old numbers on the new player); a narrow window and back; NFHub opened and closed over the
    profile; click again hides every label; PaTileClick = Popup; another save; panel = pop-up numbers for 3 players;
    key (yellow) and preferable (blue) rows on dark and light paper; HubLook = Classic; the labels stay put for 30 s
    (FM doesn't rebuild its group); the 0.75 × font size; the tile's captions fit (no "…") and the NFHUB button stays
    put in a narrow window.
- **Saved files: own presets and tabs (1.0.0, `src/SavedText.cs`, `src/SavedStore.cs`, `src/HubSaved.cs`,
  `src/HubMyPresets.cs`, `src/HubTabsSaved.cs`).** The user's 15 Dec picks: their own presets (save, apply, rename,
  delete; one list for all saves) and tabs that come back after an FM restart, one set per save. Game memory is only
  read; the only files written are NFHub's own two.
  - **Files and folder:** `presets.txt` (the user's work, written only on save, replace, rename and delete) and
    `tabs.txt` (written often), so a damaged tab file can never cost presets. Folder by History's probe-write rule:
    `<plugin>\nfhub` (beside `history`, never inside a `c_*` folder: RemoveCareer / CapCareers would trip over it), else
    `%LOCALAPPDATA%\FM27CAPA\nfhub`, else off for the launch. Reads look in both and take the newer copy (a launch that
    could only write the other folder must not lose to an older copy); writes go to the chosen folder. install.ps1 and
    the updater only replace the DLL, so the folder survives updates.
  - **Format** (`SavedText`: no Unity, FM or BepInEx code, so the offline harness compiles the very file): UTF-8 without
    BOM, `\n` (`\r\n` read too). A header line `NFHUB PRESETS 1` / `NFHUB TABS 1`, `written-by=1.0.0`, then
    `key=value` lines and blocks `[preset]`, `[tabset]` > `[tab]`, `[filters players|staff|club]`, each closed by its
    own `[end]`. Repeated keys carry lists. Free text goes through `SavedText.Esc` (`% | , =`, control characters,
    U+2028/2029 and white space at the ends as %XX; `Unesc` also reads the `Uri.EscapeDataString` form). Numbers in the
    invariant culture, bools 1 / 0, enums, positions, attributes, jobs and roles by name (all-digit text refused), so a
    reorder of NFHub's enums can't change what a file means. Only values that differ from the kind's defaults are
    written. A key or block this NFHub doesn't know is kept and written back byte for byte (an older NFHub after a
    rollback doesn't erase a newer one's fields). The header number goes up only when an existing key changes meaning; a
    file with a higher number is read but not written that launch.
  - **Value checks on read** (`ReadFilters`): ranges clamped, a reversed pair (CA 140-130) put in order (1.0.1); contract months, the position rating, the role minimum
    and the training halves snapped to the values the UI offers; foot 0-3; an unknown staff attribute, personality
    label, position, job or training dropped and counted (each was a crash trap in a query or a chip: `Staff.ByKey`,
    `FootNames[f.Foot]`); then normalised as the UI does (Free agents clears clubs, leagues and listings, no role = no
    role minimum...). Missing keys are the kind's defaults (staff AgeMax 90, JobMatch on). Caps: presets 256 KB, tabs
    1 MB (40 sets of 8 tabs), 8,192 characters a line, 256 keys a block, 4 levels. A file over its cap counts as locked:
    kept as it is, not read, not written. `WriteFilters` never writes a block over 256 lines (Parse would drop the whole
    `[preset]` / `[tabset]`): the picks written last go first (clubs, then leagues, nations, personality labels), it
    returns how many, and MySave / TabToBlock log it ("N picks not saved - over the 256-line limit").
  - **Writes** (`SavedStore`, main thread only): a click or a tab event calls `MarkDirty(file, producer, delay, now,
    tag)`, and `SavedStore.Tick` in `Runner.Update` (after `Hub.Tick`, in its own try) writes when due: presets on the
    next frame, tabs 2 s after the last change (30 s at most while changes keep coming) and at once when NFHub closes.
    The producer runs once, on the main thread; a failed write keeps its text for the retry. Atomic: `.tmp`,
    `Flush(true)`, `File.Move(tmp, file, true)`, as History; `.tmp` files older than 10 minutes are swept. A sharing
    violation is tried again; 3 failures in a row turn that file's writes off for the launch (one capa.log line, an
    amber note in FILTERS). Never on a worker thread (an exception there ends FM), never inside an FM binding callback.
    There is no quit hook, so while NFHub is open a 60 s check (the 0.3 s watch block) writes the shown tabs, from a
    side-effect-free capture, when they changed: FM closed with NFHub open loses at most a minute.
  - **Safety:** nothing is written for a file before its first read this launch, or after a read that found it locked,
    too big or a newer NFHub's. Damaged (a bad header, or no block readable): renamed `.bad`, the `.bak` loaded and
    written as the file again in the same launch (1.0.1; before, a launch without a change left no file and the next
    one started empty), else an empty start. Some blocks bad: the good ones are kept and the original is copied to `.bad` once before the first
    rewrite; if that copy fails and the file read is the one being rewritten, the write fails too (tried again, off
    after 3), so it is never written over without the copy. A `[tabset]` that can't be read as a set (no readable
    career, no `[tab]`) is kept as it is and written back. `.bak` is the copy a clean launch read, made at that launch's
    first write (not the previous write, which would be replaced within seconds).
  - **Own presets** (`HubMyPresets.cs`; D3-D8):
    - **Save as preset** before Reset all in the FILTERS head (both looks) - the only way in: the main screen's chips
      row has no link (D3: main screen unchanged; review R2-5), only the D11 / T12 notes. It opens a strip between the
      head and the columns: a name box (24 characters; always filled with a name made from the chips, "Age up to 21,
      PA 160+", without Name, Like and (1.0.1) a chip's date, following filter changes until the user types; never the lit preset's name (review
      R2-4: that made Save / Enter a one-key Replace); a built-in name gets " (mine)", a taken one " 2", so it never opens
      on Replace), **Save** (**Replace** when the typed name is one of the user's presets of that kind, case ignored: the
      same block, place and id, unknown lines kept), **Rename** (only while one of the user's presets is lit and the
      typed name is new; it changes the `name=` line only), **Cancel**, and a Dim line of what is saved and what isn't.
    - **Replace** never writes a reduced preset (T10, review R2-3): with the list read, the old preset's club / league /
      nation picks that aren't in this save (tested as QuietFilters does, not resolved) are added to the new record;
      values this FM couldn't read go with the old filters block, and the log names them.
    - Enter in the box saves 2 frames later (the runner sees the key a frame before UI Toolkit's dispatch). Esc while
      the strip is open closes the strip only, decided by "strip open", not by focus (Unity's TextField can take Esc
      first: the 0.10.21 trap); a second Esc closes FILTERS. Never a save on an edit end or on leaving the box. The box
      is in `UpdateTyping`, so FM's shortcuts pause while a name is typed.
    - **MY PRESETS** under PRESETS in BASICS (both looks): a fixed pool of 20 cells (name + ×) built once, repainted for
      the shown kind. × turns into amber "Delete?" for 4 s (armed by the preset's id); a second click deletes. 20 player
      + 20 staff presets. Names: trimmed, 1-24 characters, unique per kind (case ignored), never a built-in label of that
      kind or "Reset". Each has a stable `id=` (`next=` in the header), so a rename keeps its light and the tab names.
      FIND matches "preset my own <name>". A block NFHub can't show (an unknown kind, no name, a name used twice, past
      20 of a kind) stays in the file untouched.
    - **What one keeps** (D8): its kind (`players` = PLAYERS and CLUB / NATION, or `staff`), the filters and the shown
      sort (a Similar sort becomes the mode's default). Not the name box, MEN / WOMEN / ALL or a Like target. Saved in
      one-club CLUB: only what the chips show (no clubs, leagues, Free agents or Too good); there, presets that use Free
      agents or Too good are hidden.
    - **Apply** (in try/catch): `FromRec` with the kind's defaults, `RefreshListedIfOlderThan(15)` for Transfer / Loan
      listed, the saved sort through LoadTab's guards and `SortableNow`, then `FiltersChanged("my preset")`. Mode, MEN /
      WOMEN / ALL, ROWS and the tab stay.
    - **Lit** like a built-in, but from its own dictionary keyed `my:p:<id>` / `my:s:<id>` (never the bare label): each
      is `FilterSig` of the preset's own Filters with its places found quietly in the list read now, worked out again
      when `IndexVersion`, the presets or "list read" change, and after a save switch. A preset with places has no
      signature (never lit) until the list is read, and none lights while the shown filters hold picks that wait for it
      (`F.Pending`, not in FilterSig; review R2-2). Two presets can differ only by sort and light together; the one named
      in the title and Rename's target is the one applied, saved or renamed last (`_myAppliedId` + its Filters object,
      while it still matches; a tab or mode switch, Clear all, a built-in or deleting it forget it), else the one whose
      sort is shown, else the first (review R2-1). `ListTitle` names a tab after an own preset first.
    - **Hooks:** HubSaved.cs declares four `static partial void` hooks that HubMyPresets.cs implements and the Hub calls
      (an unimplemented partial call compiles to nothing): `MyPresetBoxFocused` (UpdateTyping), `MyPresetKeys`
      (Hub.Tick after NumBoxTick, `else if (taken) { }` in the Esc ladder before FILTERS), `MyPresetTitle` (ListTitle,
      first), `MyPresetsSessionReset` (ResetSession).
  - **Tabs, one set per save** (`HubTabsSaved.cs`; D1, D2, D9 and the review's addendum):
    - **Which save:** History's career id (`MemReader.Hist?.CareerId`), cached as `_tabCareer` whenever a list is
      published. It can't be read in `ResetSession`: the snapshot that holds it is dropped before (`Invalidate` ->
      `DropIndex`). It is 0 with the history off, no folder, fewer than 100 newgens or no exact date; those saves
      share one set (`career=0`). While the id isn't decided yet (CareerId 0 and Saved 0: a new career until its first
      reading is written, about 0.1 s) `TabsSavedTick` waits, 10 s at most; a refused or failed write (Saved -1) gives
      the shared set (1.0.1). When the write was refused because a history file was in use (`History.WhyLocked`), no
      set is brought in and none is written: the next list decides (until then `MyResolveWaiting` leaves the carried tabs' waiting club names alone too).
    - **tabs.txt:** one `[tabset]` per career (`career=<8 hex>`, `last=` the UTC date it was last used, `shown=` 1-based,
      `used=` the last-left order JumpTab picks by), each with up to 8 `[tab]` blocks. At most 40 career sets: the
      oldest by `last=` goes (logged), never the shared set or the one being written.
    - **A tab:** mode, the three sorts, MEN / WOMEN / ALL, the FIND text, its place (`mode|page|rows per page|scroll in
      rows|follows the mark`: rows, not pixels, because RowH is 28 in Skin and 34 in Classic), the marked row and the
      page as person references (with the page's pitch position), `list-title` (`ViewTab.SaveTitle`: the list title
      without the name box's quoted text, review R5-3; the filters' `name=` keeps it), `preset=` (a built-in label: on
      restore `_presetSig[label]` is seeded again, never for "Reset"), and the three modes' filters. Never a page title,
      DetailName or SimName; the list title may name a Similar target ("Like Haaland") as its chip does. DetailK and
      Compare's picks are not kept.
    - **The plan** (`SavedText.PlanTabs`, pure, so the harness tests it), on each save's first list (`TabsSavedTick`:
      every frame before Hub.Tick's "not open" return, and in Open before the first build): **Replace** (the tabs are
      untouched since FM start, or carried from the save before and none of them touched: the saved set takes their
      place), **Merge** (the user changed them while the list was read: theirs stay first, the saved tabs used most
      recently fill up to 8, the rest counted and logged), **Adopt** (no saved set: the user's tabs become this career's
      set), **Plain** (no saved set and the tabs were carried, none touched: one plain tab; the old save's tabs never
      become the new save's set), **Flip** (0 -> X: a brand-new career gets its id at its first history write; its tabs
      become X's set and the shared set isn't touched again), **Stay**, **Wait** (no list yet: changes stay in
      memory). Flip and the Merge on a new id are for 0 -> X only (1.0.1): X -> Y with both ids known, or X -> a full
      list with too few newgens for an id, is another save whose load wasn't noticed yet, so TabsSavedTick runs
      Hub.ResetSession first and the plan sees carried tabs.
      "Untouched" = `TabsSig()` as at FM start: the tab count and each tab's `TabSig` (mode, MEN / WOMEN / ALL, page /
      mark open, the three FilterSigs). The shown tab's index is not in it (review R1-1: a tab click is no change), and
      sorts are left out on purpose (a Similar sort falls back by itself after a switch).
    - **Carried tabs** (ADDENDUM A, review R1-1: `TabStart.CarriedEdited`): at a save switch every tab is marked
      `Carried` with its `CarriedSig` (its TabSig then). On the new save's first list `TabStartNow` lists "yours": the
      tabs made after the switch (FM's NFHUB button included) and the carried ones whose TabSig moved (the shown one from
      a fresh capture, never its snapshot). None: Carried (Replace or Plain). Some: only those stay (`TabPlan.KeepTabs`,
      in tab order, 8 at most): Merge with the saved set's most recently used tabs after them, or Adopt of just those;
      every other carried tab closes (`KeepOnly`: the shown tab stays when it is kept, else the first kept one is
      loaded). Clicking between carried tabs or closing them is no change. The marks are cleared after every plan. A
      list published mid-frame (index thread) can't make carried tabs look changed: MyResolveWaiting and the NewTabWaits
      gender line wait until TabsSavedTick has planned that list (`IndexVersion == _tabListVer`; review R3-1 / R4-1 /
      R2-6), and the picks are then found by ResolveAllPending (`_autoDirty`, the waiting place kept).
    - Closed, a plan is applied data-only (`LoadTabState`: statics and `_tabs`, no UI) and Open paints it; open, it is a
      tab switch (LoadTab) in the same frame.
    - **Write guard** (`SavedText.CanWrite`): no write while the career is unknown, nor before the plan ran for that
      career in this save (`_restoreCheckedFor`), so a plain tab never overwrites a saved set. Every write serialises
      the whole `TabSetFile` kept in memory; the producer holds the career it was made for, and a pending write of
      another career is flushed first, never written as the new one's.
    - **Saved:** on a tab click, close or new tab, both JumpTab paths and Close other tabs (2 s later), on NFHub's Close
      (at once), by the 60 s check, and at a save switch (below).
    - **Pages and places wait for the list:** `ShowTabPage` holds a tab's page while its mode's list is null (before, it
      cleared `DetailIdx` and the page was lost), `PlaceOnOpen` keeps the place, and DetailTick / StaffDetailTick move
      an open page into the shown tab (held) when the list goes; `TabPageWaitTick` opens it again when the list is back.
      A user change of the filters, sort or MEN / WOMEN / ALL drops a waiting place, not a page.
    - **Close other tabs** (D9): a pooled Btn at the end of the tab row (Th.Link in Skin, Btn's own box in Classic),
      shown with 2+ tabs; only the shown tab stays, as it is.
    - `HubKeepTabs=false`: tabs.txt is never read, so SavedStore never writes it; the waits and the save-switch fix
      still run.
  - **Another save in the same FM run (D10).** `MemReader.NewSession` has already dropped the old list when
    `ResetSession` runs, so no name can be looked up then. First `TabsBeforeSwitch` writes the old save's set now
    (`FlushNow`, not a later producer) under its cached career, from the snapshots, the captured people and the
    PlaceBook. Last `TabsAfterSwitch` turns every club / league / nation id of the live Filters and every tab's into a
    Pending reference from the PlaceBook (`PlacesToPending`), clears the book, marks every tab carried (with its TabSig:
    "Carried tabs" above) and drops the own presets' signatures. The bug it fixes: tabs kept the raw ids, and ids are
    per save (Leeds United is club 394 in c_1a2b3c4d and 426 in c_5e6f7a8b in the logs), so a Leeds pick filtered on
    another club or showed "club #394". The PlaceBook (`(kind, id) -> reference`) is filled on every Requery /
    RequeryStaff with a list, over every Filters (`NoteAllPlaces`), when a reference is found, and when a preset is
    saved.
  - **Clubs, leagues, nations** (`PlaceRef`): `nation=id|code|name`, `club=id|country code|short|name`,
    `league=id|nation code|short|name`. `SavedText.ResolvePlace` against the list read now: the id when its folded name
    or short name matches and the codes agree (review R1-4, this step only: when both are known; presets, the shared
    set and carried tabs come from another save, where the id can belong to another item), else the one item with that
    folded name (narrowed by the country code; leagues by short name and code), else left out. Waiting references
    (`Filters.Pending`, not in FilterSig) filter nothing until found (no "club #394" chip; a Dim "N picks wait for the
    player list"). Each match by name and each drop is logged. A preset is never written back reduced. All of a kind
    left out: that filter isn't applied (the list widens) and the amber D11 note says so ("Leeds United isn't in this
    save - shown without its club filter", `Filters.PlaceNote`), on the chips row and under the FILTERS head, until the
    filters change. A name that matches more than one item is dropped too, with its own words (review R5-2: "X matches
    2 clubs in this save - shown without its club filter; pick it again"; two or more: "... each match more than one
    club ..."), and the apply log counts it as "left out (the name matches more than one)", not "not in this save".
  - **People** (`PersonRef`, tabs only): `uid|fingerprint (8 hex, or -)|birth year|birth day|newgen|staff|index hint`.
    The fingerprint is History's `PersonHash` (FNV-1a over "First|Last|Y|D"). Found through the new `MemReader.ByUid`
    / `StaffByUid`, which refuse uid ≤ 0 and a uid that appears twice (newgen uids repeat across careers), and taken
    only with the same fingerprint (none: the same birth date and newgen flag). Captured when a page opens, a row is
    marked or a Similar target is set (ADDENDUM B), never at write time. Index is a hint only (it is per save). Not
    found: left out and logged; the tab shows its list.
  - **capa.log** (capped, never a path or the Windows user name: `SavedStore.Scrub`, IO errors as type + HRESULT):
    "NFHub saved files: using the mod folder", "presets.txt - 3 player / 1 staff presets read (written by 1.0.0)",
    "wrote tabs.txt (1,234 bytes, 2 ms)" (the first 20, then every 50th), damaged / locked / newer lines; "NFHub saved:
    club 'Leeds United' (id 394 in the file) is id 426 in this save - found by name" (100); "NFHub my preset: saved /
    replaced / renamed / deleted / applied / refused ..." (200); "NFHub view tab: this save's tabs (career c_1a2b3c4d):
    4 tabs brought back, tab 2 shown", "no saved tabs for this save (...) - it starts with one plain tab", "you changed
    the tabs while the list was read: kept yours, added 3 tabs saved (1 left out: 8 tabs max)", "saved the tabs of
    career c_... before the save switch (5 tabs)", "save switch: N club / league / nation picks wait for the new save's
    list", "restored people: ...", "tab sets: 41 saves, the oldest (last used ...) dropped", "tabs saved (why), N tabs
    of career c_..." (60); "mem: N unique ids appear twice - left out of the uid lookup". After the review: "you changed
    1 tab after the save switch: kept yours, added 3 saved tabs; 7 carried tabs closed", "no saved tabs for this save
    (career c_...) - kept 1 tab you made or changed after the save switch as this save's tabs; 7 carried tabs closed",
    "tabs merged: list '...'" / "kept for this save: list '...'" (the kept tab loaded), "N picks of a tab not saved -
    over the 256-line limit of a filter (said once)"; "NFHub my preset: '...': N picks not saved - over the 256-line
    limit of a preset", "'...' replaced - N club / league / nation picks not in this save kept in it (...)", "'...'
    replaced - what this FM couldn't use in it goes from the file: ..."; "NFHub saved files: presets.txt: the .bad copy
    couldn't be made (IOException 0x...) - not written over without it".
  - **Privacy:** no person names on disk: people are uid + fingerprint. What is kept as typed: a preset's name, the
    name box and FIND text of a tab (the name box in the filters' `name=` only), and its list title (which can say
    "Like Haaland"; since the review it leaves out the name box's quoted text: `ViewTab.SaveTitle`).
  - **Tests** (offline, outside the repo and the game): `savedtest`, a .NET 10 console app like histtest. It compiles the
    shipped SavedText.cs, SavedStore.cs and History.cs with small stubs and reads the rest of `src` as text. Under
    en-US, de-DE and tr-TR: 5,000 random records per kind round trip (a file NFHub wrote is written again byte for
    byte), defaults, about 70 bad values, 10 MB lines, 20,000 fuzzed files, escaping, versions and unknown keys, the
    store (folder fallback, no write before the read, debounce, `.bak` / `.bad`, a locked file, too big, newer, a crash
    between `.tmp` and the move, the tmp sweep), the resolver (Leeds 394 -> 426), people (10,000 names hashed as
    History.PersonHash does), the tab plan (FM start, X -> Y with and without a set, the shared set, 0 -> X, 41 sets, a
    plain tab never overwriting a set, the merge) and capa.log privacy. Source checks: every `Filters` field mapped in
    ToRec / FromRec / CopyFilters, Pending and PlaceNote not in FilterSig, the hooks, the Plugin wiring, ByUid's
    duplicate rule, line endings. 1,326 checks pass on the merged tree after the review fixes (the 256-line cap, carried
    tabs the user edited, a kept rejected `[tabset]`, the `.bad` copy rule, codes in the resolver's first step);
    `mutate.js` plants 39 deliberate bugs and each makes it fail. The own presets' text side (`MyPresetsText`) has 36
    more checks (x 3 cultures) in a separate copy.
  - **Known issues (review, not fixed):**
    - R1-6: a crafted tabs.txt of many thousand tiny `[tabset]` blocks (under the 1 MB cap) makes the twin check and
      the 40-set cap quadratic: a long freeze at the first tab write. NFHub itself never writes more than 41 sets.
    - R1-7: when the newer of the two folders' copies is damaged and no `.bak` parses, the other folder's main file
      isn't tried; the first write can then replace that good copy without a `.bak` (rare: needs both `.bak` missing).
    - R5-1: presets past 20 of a kind (hand-edited or shared file) stay hidden; after a delete, a new preset lands after
      the hidden one in the file and is the one hidden at the next launch (nothing is lost on disk).
    - R1-4 (the rest): a single by-name match (a club's full name, a league's short name) isn't checked against the
      code, so a pick whose own item is missing can land on another country's same-named one, logged "found by name".
  - **Unsure until the first in-game runs:** everything on the game side has only been compiled and checked as text
    (HubSaved.cs, HubMyPresets.cs, HubTabsSaved.cs, and the plans as ApplyPlan carries them out): the strip, MY PRESETS
    and Close other tabs on light paper, dark paper and in Classic; the box's focus on the frame the strip opens; Enter
    and Esc in the box; a saved preset lighting after its apply (its log line says when the signature and the filters
    differ); a restore while NFHub is open or closed; a page and place waiting through "Locating…"; the save-switch
    write; the 60 s check; Leeds found by name in the other save; nation and league ids across saves; after a save
    switch, a tab clicked or edited before the new list (only the edited one kept, NFHub open and closed).

- **NOTE: the user's own text (1.0.1, `src/HubNote.cs`, `src/NoteText.cs`).** The user (1 Jan 2027): a note tab next to
  LIST, "type anything you want", saved across all saves.
  - **An overlay, not a mode:** over the list or the page, as Compare. `CloseCompare` calls `CloseNote` first, so a mode, a
    tab, FILTERS, a page, the name box and NFHub's close all close it. `ListCovered` and the row asks count it. `AddNote` has its
    own try: if the box can't be built, only the NOTE button goes.
  - **Room:** the name box went from 214 to 160 px.
  - **Typing:** `NoteHasFocus` is part of `UpdateTyping` (FM's shortcuts pause). `selectAllOnFocus` / `selectAllOnMouseUp` are off:
    otherwise the first key after a click replaces the whole note. On Esc Unity's TextField puts back the text it had when the
    caret went in; `NoteRule.Look` never takes that text once the caret is gone, and puts the note back in the box.
  - **note.txt** (SavedStore's rules; failed writes are tried again at the next change, as list.txt): "NFHUB NOTE 1", one
    `[note]` with `text=` lines of up to 800 characters, no career. Written 1 s after the last key (at most 30 s while typing goes
    on) and when NOTE closes. Locked or newer: the box is read only. The log gives its length, never its text.
  - **Tests:** round trips (10,000 of the longest escapes, emoji, random text), restart, damaged, newer, failed writes, and
    `NoteRule`, outside the game.
  - **First in-game run (1 Jan 2027, the user):** works; written on the pause after typing and there when opened again, no
    errors in the log. Not confirmed one by one: light paper and Classic, the bar at 1,920 px, a long note's scrolling.

- **LIST: the user's own player list (1.0.1, `src/HubList.cs`, `src/ListText.cs`).** The user (28 Dec 2026): a tab
  called LIST after CLUB for "the player i want to scout or buy", filled with an "Add to list" button on the player page.
  NFHub's own list: FM's shortlist is neither read nor changed.
  - **The mode:** `_listMode`, `ModeOf` 3, beside PLAYERS 0, STAFF 1, CLUB 2, with filters (`_listF`), a sort (PA) and a
    place of its own, per NFHub tab. Everything kept per mode has `ModeCount` places: `_modeSorts`, `ViewTab.Sorts / Like /
    LikePos / FExtra`, `ModeWords`, `_layoutLogged`; `ViewTab.FiltersOf(mode)` gives a tab's filters. `Requery` keeps the
    players `OnList` before every other filter. MEN / WOMEN / ALL isn't applied (`PaintGender`, `TreeGenderOk`,
    `GenderClash`): who is on it is the user's pick. FM's NFHUB button and Compare's Open page leave LIST for PLAYERS when
    the player isn't on it, as they do in CLUB.
  - **Room:** the name box went from 260 to 214 px, what the LIST button takes: with MEN / WOMEN / ALL the bar has none
    to spare (measured in the UI dumps of 10 and 14 Dec: about 40 px on a 2,073 px wide screen with FAST CONTINUE).
  - **The button** (`_dListBtn`, `PaintListButton`): after "+  Compare", also with `HubSimilarCompare` off. "Remove from
    list" when he is on it; dimmed: "List is full" (200 in the game, or 250 with the ones who left it), "Can't be listed
    (no ID)" (unique id 0, or one two players share: he couldn't be found again; none of the 123,059 players of the user's
    save). A player taken off while his page is open stays in the results behind it until the page closes (`_plStale`,
    `ListStaleTick`), so ‹ › goes on from his place; `Requery` then follows the marked row into the shorter list.
    Adding someone replaces an entry with the same unique id only when the birth date is the same too (`HimRenamed`): an
    older save of the career can give a newgen's id to another boy, and both are on the career's one list.
  - **list.txt** (SavedStore's rules: `.bak`, `.bad`, locked, newer, 1 MB; unlike presets and tabs, 3 failed writes don't
    switch it off for the launch: the next change writes all of it, `OffFails`): "NFHUB LIST 1", one `[list]` per save with
    `career=`, `last=` (UTC, changed last) and a `player=` line each (`PersonRef`, no name). Never more than 250 players: a
    block of more than 256 lines would be refused whole. 40 saves and the
    shared list. Lines and blocks NFHub doesn't know are written back. Written on the frame after each click.
  - **Which save** (`PlayerListTick`, right after `TabsSavedTick` in `Hub.Tick` and `Open`; `ListText.Take` is the pure
    rule): the career id TabsSavedTick settled on, so the same wait for a new career's id and the same reset when a list
    turns out to be another save's, with `HubKeepTabs` on or off. Not known (id still to come, `WhyLocked`, `WhySetUp`):
    memory only, and what was added joins the save's list once it is known; past the wait for a new career's id the status
    line says "Your list isn't loaded" / "not saved yet: press Read again" (`ListSaveUnknown`), never "empty". 0 -> X (a
    career got its id): the shown players who are in this game go along. After a restart nothing says whose the shared list's
    players are, so an empty list names the ones who are in this game (`ListEmptyText`) and moves nobody. `ForgetList` in ResetSession writes what waits, then empties the shown list.
  - **Nobody goes by himself:** a player the read doesn't have (retired, a read that ended early, another save's in the
    shared list) stays in the file and is counted in the status line. Only the button removes.
  - **capa.log:** "NFHub list: career c_642f0f0c: 3 players, 3 in the game now", "added X (index N), 4 players", "removed ...",
    "N of M players not in this player list - kept"; "NFHub saved files: list.txt - the list of 1 save read, 3 players".
  - **Tests:** `savedtest` F (format, caps, Take) and G (HubList.cs's own methods with the shipped TabsSavedTick: restart,
    switches noticed and not, a new career, locked, set-up, shared, full, no id, renamed, damaged, newer). `dlltest` (new):
    the compiled mod without FM (Unity's colours left out): a tab of every mode through TabToBlock / TabFromBlock, CaptureShown /
    LoadTabState, F's setter, and Requery in LIST, PLAYERS and CLUB on made-up players.
  - **Review (28 Dec 2026):** four angles, each finding checked by a second reader: nothing high or medium, nine low ones. Seven
    fixed (the words when the save isn't known, the birth date rule, who goes along on 0 -> X, the 200 places, Back's page, the
    write retry, the README's 20 saves), each code fix with a test that fails without it. Two only said on screen: what is
    added while NFHub doesn't know the save is lost if FM closes before a Read again, and players left on the shared list
    are named, not moved.
  - **Not covered:** players added while the save isn't known, then another save loaded without NFHub noticing the switch:
    they would join the other save's list (two rare cases at once; only thought through, not tested).
  - **First in-game run (28 Dec 2026, the user):** three players added, each written to list.txt within a millisecond; the
    save loaded again: 3 of 3 found; no errors. The bar fits on dark paper with MEN / WOMEN / ALL and FAST CONTINUE (screenshot).
    Not seen yet: light paper and Classic, the bar at 1,920 px, removing a player, another FM start.

- **Attribute minimums at CA or at PA (1.0.1, `HubFilters.AttrSlot`, `Filters.AttrPa`, `Model.WeightTable`).** The user (28 Dec
  2026) drew "CA or PA" between an attribute's name and its − n + in FILTERS › ATTRIBUTES. Each players' slot has a joined
  CA | PA switch there: CA (the default) = the value now, PA = the number NFHub's player page shows after its arrow. The
  name gives up the switch's 88 px, so the steppers stay in line.
  - **Which attributes:** `Model.Grows`, 43 of the 54: not Determination, Eccentricity, Punching and Rushing Out (they don't grow
    with ability), the hidden five and the feet, nor the personality values. No switch in STAFF.
  - **The rule** in `Requery`: a value that is there now passes; else `ProjectAttr` with the page's group
    (`GroupFromRatings`), `Growth` and age (24 while the date isn't known), and the weight from a table worked out once per
    query. From 28 nothing grows, and an attribute the page doesn't list for his group (a keeper's Finishing) has no
    estimate: PA = now for both.
  - **Seen as:** the chip and the tab's name "Corners 12+ at PA"; `FilterSig` gets a "p" (now: no trace, so presets stay lit).
  - **Saved** (tabs, own presets): `attr-pa=Corners,Pace` beside the `attrN=` lines, by name. An older NFHub keeps the line
    unread and filters by the value now.
  - **Tests:** `dlltest`: 60 random filters on 20,000 random players keep exactly the players the page's rule, written out
    again there, gives; 125,000 players with six attributes at PA: 23 ms (now: 12 ms). `savedtest`: round trip, order, unknown names.
  - **Unsure until seen in the game:** the look of the switch on dark and light paper and in Classic.

### Staff search

The **STAFF** button in the top bar switches the search to every staff member in the
database (about 50,000 in the Nov 2026 test save). Each mode keeps its own filters and sort.

- Filters (same big filter screen): name, age (up to 90), CA and PA ranges, growth,
  nationality, and up to 6 staff attribute minimums from the 22 staff attributes. The ROLE
  column replaces the positions.
- **Roles:** FM's 24 staff jobs, grouped:
  - Coaching: Head coach / manager (FM's Head Coach job), Assistant manager, First-team coach (FM's Coach job), Fitness coach, Goalkeeping coach,
    Set piece coach.
  - Youth: Youth coach, Head of youth development, Youth team manager (U18/U19/U21 head
    coach), Youth assistant.
  - Recruitment: Director of football (FIND also knows it as "general manager"), Technical
    director, Chief scout, Scout, Recruitment analyst, Loan manager.
  - Analysis: Performance analyst, Head performance analyst.
  - Medical: Head physio, Physio, Head of sports science, Sports scientist, Chief doctor,
    Doctor.

  Picking one sorts the list by that job rating. A job rating is NFHub's own. It is the weighted
  average of the job's key attributes (table in `StaffData.cs`; Coach and Head of youth development
  use FM's own key attributes from the staff profile). It is shown on a **relative 1–20 scale**:
  20 = the best qualified person in the game for that job, and anyone above shows 20. "Qualified"
  is the coaching-qualification byte at P+0x13C: 1–7 = a licence (1 = continental pro), negative =
  studying for one, 8 = none. Board members are 0, and FM's database gives many of them 20s, so
  they would otherwise set the top. These aren't FM's stars, which aren't in memory. capa.log
  lists the 20 for each job ("staff job ratings").
- **Only people in this job** (on by default, in the ROLE column). With a job picked, the list keeps
  only people whose job is that job. That is their club job, else their national-team job, else, for
  a free agent, the job he wants. A head coach is not listed as a coach, because as the manager you
  can't sign him as one. Head-of variants count with their base job (Physio and Head physio).
  Youth-team titles map to the youth jobs ("Under 19s Head Coach" = Youth team manager). The jobs
  come from FM for the pages you look at, like the board check, so other jobs drop out a moment
  after they first show. Titles NFHub doesn't know stay listed and are logged. Turn the toggle off
  to rate everyone as that job. Jobs change during a save, so when NFHub opens on a later in-game
  date than the jobs were learned on, they are asked again (board seats stay cached). The wanted
  job counts only once FM has answered that the person has no club and no national job; a missing
  answer leaves the job unknown, and he stays listed.
- Presets: Best managers, Top coaches, Top scouts, Young talents (age ≤ 40, PA 150+), Reset.
- **TRAINING ROLES (0.10.23, the user's request 11 Dec: a box between ROLE and NATIONALITY).** FM27's nine training
  categories from Training > Coach Assignments (`Staff.Train`, `Staff.TrainDefs`). A pick sorts the list by the
  category (`SortKey.Training`, `Filters.Train`), puts FM-style stars before the VALUE text (`Th.NewStars` /
  `Th.ShowStars`: NFHub draws its own star pictures, white 32px textures tinted FM's gold, because FM's
  `fm-star-rating-star` classes belong to FM's star control and aren't sure to reach NFHub) and the header reads
  "TRAINING: <category>". A job pick stays a filter; the last of the two picked decides the sort (`FixStaffSort` when
  one goes): with the job last the header reads "ROLE RATING · <short> STARS" and the job's number comes first. Unpicking a
  training clears its star floor too (both ways: its button and the chip's x). The column shrinks to one button a line
  (min 140 px) so the staff filter screen fits where it fitted before. "Stars at least" (`Filters.TrainMinHalves`) keeps 3-5 star coaches. The staff page has a TRAINING box
  (all nine, best first).
  - The formula: FMRTE 27.0.1's, as the FM27 live editor copies it (github.com/Jackhamerp24/Football-Manager-27-Editor,
    TrainingRatings.cs): main coaching area x6 + second x3 (Possession x3 with Tactical / Technical x6), one-area
    categories x9, + 2 x (Determination + Authority + Motivating) = a sum out of 300. Set Pieces = Set Pieces x6 +
    Tactical Knowledge x3 (fmcalc FM26/27; FMRTE swaps them). Stars = (sum / 30 + 1) half stars, at most 10 (FM18's
    bands, tested in game then: 270-300 = 5 stars). The number shown is sum / 15 (1-20).
  - Checked 11 Dec 2026 with the bridge (read only: `/table` on Coach Assignments gives each assigned coach's
    `StarRange`, FM value v = 10 + half stars; `/get … contexts=true` gives `BestTrainingCoachingCategoryName`, only
    for the manager's own club): all 14 Chelsea coaches on one category exact; FM's best category = NFHub's best for
    all 15 (the human manager and Glenn van der Kraan tie two categories). FMRTE's own rounding (nearest half star) got 4
    of the 14 wrong; FMRTE's Set Pieces weights make MacPhee best at Possession Tactical (FM: Set Pieces). A coach on
    two categories gets fewer stars in FM (John Terry 3.5 and 3 where NFHub says 4): NFHub rates a coach on one.
    FM shows no stars for categories a coach isn't assigned to, so other coaches can't be checked against FM.
- **FM's staff profile: numbers, not words (0.10.23, `StaffProfile.PaintAttrs`, config `StaffAttributeNumbers`).**
  FM27 (since the 9 Dec update at least; the 5 Dec UI dump had numbers) shows staff attributes as words (Good,
  Competent, Reasonable…). 11 Dec UI dump (Ianni): the word is SIText `#adjectives-badge` (class
  `coaching-rating-*-text-colour`) in the row's `#adjectives-container`; the 5 Dec layout had a number in `#attribute-value`
  (the first 0.10.23 build looked only for that). Rows are found by `#attribute-name`; where the row's badge (else
  value) is a word and the name is one of `Staff.Attrs` (by its Label; FM writes "Analyzing Data", NFHub's label is
  "Analysing Data": both are matched - the 11 Dec test found it left as "Unsuited"), FM's text is hidden and the
  memory value (1-20) is drawn in its place, right-aligned, in FM's text size for that row and NFHub's own attribute colour (`Th.FmStaffAttr`, 11 Dec: the user asked for FM's staff profile to match NFHub's staff page; first build: FM's word colour). The job ratings NFHub writes into FM's Preferred Jobs list take the same colours. FM's
  text isn't changed: SIText styles its text asynchronously (m_preStyledText, m_onStylingRequestComplete) and would
  put the word back. Rows are recycled, so every row is checked again 3 times a second. capa.log "staff attribute
  numbers" lists each person's words and values once, and which values each word went with so far (FM's bands).
  Only rows whose name's parent's parent is `#container` count: a section header's ("Knowledge") is the whole
  right column, whose first badge is Adaptability's, and took that number away again on every step (11 Dec
  screenshot: Adaptability alone still "Very Good").
- Columns: JOB, CLUB, NATION (from FM for the visible rows), CA, PA, +/-, and BEST AT (the
  two best role ratings) or ROLE RATING once a role is picked.
- JOB is FM's job title, the line under the name on FM's staff profile. It is the first real one of:
  - `PrimaryClubJobRecord.JobString`, the club job (FM's own "club job" table column sorts by this);
  - `NationContractJob.JobString`, the national-team job (the same record type, inferred: FM's
    "international job" column sorts by its `JobType`);
  - `PreferredJob.JobString`, only for free agents (`IsUnemployed`). It is shown dimmed, as FM's
    profile shows it, and CLUB says "Free agent".

- **Header hover kept the numbers (12 Dec 2026).** FM's staff and Coach Assignments columns are matched by the hidden
  tooltip under each header ("Determination" under "Det"). While FM shows a tooltip (the mouse over the header) it isn't
  under the header, so the column lost its match: the user, on a job applicants table, "when i hover the mouse over the
  coloums the numbers gone" (capa.log: 5 attribute columns, then 4, 3, 2; with fewer than 3 and no Name column no row is
  trusted). A tooltip can stay away after the mouse left (3 columns without one at once). `KeepKnown` keeps a column's
  match by its address (static `_known`, outside the table entries, which are dropped 20-30 s after the table was last
  seen) while the header's own text stays the same and no tooltip text is under the header (`TipText`); a column never
  matched gets its header text's meaning learned from tooltips (`_byHead`, "Det" -> Determination; a text seen with two
  meanings, "Fitness", is never used alone; only in a staff / training table, never for a Position / Ability / Potential
  header). A tooltip under the header decides (one naming nothing NFHub knows drops the match, logged "its tooltip now
  says"). Review (wf_018f1538): a cell no longer under a training
  column loses its number every pass; log signatures are sorted (a re-added column comes last). The log now says "too few of FM's words to check" for that case instead of
  "don't fit (2 of 2)".
- **Coach Assignments numbers (12 Dec 2026, Training > Coach Assignments, UI dump ui_015446).** The user picked
  "Coach Assignments numbers". FM's table has a row per coach and a column per training category (tick box + FM's
  stars in every cell). The columns are found by their header tooltip,
  FM's category name on the first line and the trained attributes below ("Attacking - Tactical\nComposure, Flair, Off
  The Ball"; `Staff.TrainByHeader`, `TableInfo.TrainCols`). Each cell gets FM's own stars as a number from 1 to 5
  ("3.5"; the user: "has to be from 1 to 5 matching the stars"; a first build with NFHub's 1-20 number was dropped
  before release), read from the cell's FMStarRatingTemp like RoleNumbers (20 = 5 stars, 11 = half a star, 1-10 the
  youth scale), at the cell's right end in NFHub's attribute colours (stars x 4 on the 1-20 scale); none when the column
  is too narrow (10 px inset + 4 px + ~9 px a character right of the stars: "4" 23 px, "3.5" 41 px; a range
  "3.5-4.5" needs 77 px, so in a default 177 px column, ~75 px free, only single values show - FM sends one value for
  your own coaches). The log line per coach puts FM's raw value next to NFHub's stars for the
  coach given only that category (`Staff.TrainStars`); FM gives fewer stars to a coach with several categories.
  Rows go through the staff path (person by the row's reference, name check against the "Coach" column). Before, the
  headers "Goalkeeping", "Fitness" and "Set Pieces" were taken as staff attribute columns (capa.log "FM's words don't
  fit James Simmonds's values (0 of 0)", harmless); training columns are never attribute columns now. The coach panel
  under the table (selected coach: attributes as words, built like the profile's) gets numbers by
  `StaffProfile.PaintAttrs(panel, coach, "assignments")`; the coach: a person reference with the panel's name on the
  panel's bindings, else the same name's table row. The human manager isn't in NFHub's staff index: his panel keeps FM's
  words (his row's star numbers need no lookup). Setting: `StaffAttributeNumbers`.
- **Staff CA / PA tiles in the staff profile header (12 Dec 2026).** The user picked "Staff CA/PA tiles on FM's staff
  profile header, like the CA/PA tiles on a player's profile". `StaffProfile.PaintTiles` puts two tiles (ProfileBadge's
  `Tile`, not clickable, no "›") at the right end of the header's name row: the child of
  `#report-player-full-header-max-body` that holds the big name (`fm-universe-20px`), placed absolutely at its right end
  as the player's (UI dumps of 5 and 11 Dec: that row is 1093 px wide, FM's name block uses 203 px). The row is
  `flex-1-0-0` (only what the other header blocks leave), so in a narrower window the tiles would cover FM's name, job
  and age: they are hidden while the free width right of FM's blocks is less than theirs + 16 px (review, 12 Dec). Shown only when NFHub's
  staff index has the person under the header's name (`Staff.SameName`); hidden for the human manager and anyone NFHub
  doesn't know. No name row (another header layout): no tiles, logged. Frames and captions are coloured again when FM's
  paper is decided after the build. Setting: `ShowProfileBadge` (as the player tiles).
- **Staff hover card and staff tables (12 Dec 2026).** The user, on Club > Staff > Coaching Team ("fix here number not showing", dump ui_235149):
  - *Hover card.* Hovering the small preview icon next to a staff member's name opens FM's card in the floating layer (`#FloatingElement` > FocusContentSection `.sitooltip-floating-element` > ... > `#NonPlayerAttributes`), not a `NonPlayerReport`. Its attribute rows are built like the profile's, so `StaffProfile.PaintAttrs(tile, person, "card")` paints them. The person: a person reference on the card's own bindings (the node, or its Person / Player / binding child), then up the bindings to the table row's item (the node under `Items`: there one child deeper too; never across to the list's other items, `Items.0` is someone else). Taken only when the name equals the card's header (`fm-universe-regular-18px`); else the person the same name's table row showed in the last 10 s (`TableColumns.StaffByRowName`). No job numbers on the card (its job column is too narrow).
  - *Staff tables.* FM's short headers (Att, Def, GK, Fit, Pos, Set, TCo, Tec, Yng) have hidden tooltips with the full names. A column whose tooltip is a `Staff.Attrs` label is an attribute column; "Pos" there is Possession and is never taken as the Position column (before, "CA – PA –" stood in the Possession cell). A row whose reference index is in the staff index (and not the player index) takes the staff path, never FM's player lookup: each staff miss there counted towards re-reading the whole player list (capa.log 11 Dec 23:51:12). The true 1-20 number is drawn over each word (label `capa-sattr` on the cell, FM's word hidden). The first build also put the true staff CA / PA in a CA / PA box at the right of the first attribute cell; the user took it out the same day ("can we remove this from here i think its bug/not looking good over here", on the Coaching Team and a job advert's applicants). Staff rows now get no box (also not a staff member in a player table's Position cell), and a box a recycled row kept from a player is hidden. Staff CA / PA is in the staff profile's header tiles instead.
  - *Safety.* Numbers only where the row's Name cell (or the card's header) names the person, and where most of FM's words fit the values (`Staff.WordFits`: Unsuited 1-3, Reasonable 4-6, Competent 7-9, Average 10-11, Good 12-14, Very Good 15-17, Outstanding 18-19, Elite 20, one step of slack; fewer than half of 3+ known words: another person, FM's words stay). The profile uses the same check. A view that drops its attribute columns gets FM's words back (`RestoreStaffCells`).

  FM answers "-" for "no job of this kind". Tested in game (0.6.1), these never answered outside
  FM's screens: the person's plain `JobString`, which needs a team context, and
  `PrimaryClubJob.JobString`. `PreferredJob` answers for everyone, but for someone employed it
  is only his wish, so it isn't shown for them.
- **Board members are left out** (config `HideBoardInStaffSearch`): presidents, owners,
  chairpersons, directors, managing directors and chief executives can't be signed, and FM shows
  no data for them. Their numbers are odd too: FM's database gives many of them 20s in coaching
  attributes, so they topped the Coach list. Memory doesn't mark them; no byte or pointer on the
  person separates them, so board seats are probably kept on the club's side. NFHub therefore asks
  FM for the jobs of the people on the current page and the next ~7 pages. It hides anyone whose
  club or national job, or (with no job) preferred job, is a board title. The answers are cached
  for the loaded save, so a board member drops out a moment after he first shows up, and the
  status line counts the hidden ones. Titles are matched exactly ("Director" is board, "Director
  of Football" is not) and in English: in another language FM nobody is hidden. capa.log lists
  each hidden and kept title, and FM's job type number for the first 100 people, for a
  language-independent filter later.
  Confirmed in game (0.6.3): hidden Director, President, Managing Director, Owner, Chairperson and
  free agents preferring Chairperson; kept every staff title seen (Head Coach, Assistant Coach,
  Technical Director, General Manager, Chief Scout, Head of Youth Development, physios, doctors,
  analysts, youth-team coaches, Loan Manager...). FM's `PrimaryClubJobRecord.JobType` numbers:

  | Number | Job | Number | Job |
  |---|---|---|---|
  | 0 | no club job | 26 | Fitness Coach |
  | 4 | **Chairperson** | 34 | Goalkeeping Coach |
  | 6 | **Director** | 38 | Chief Doctor |
  | 8 | **Managing Director** | 40 | Head of Sports Science |
  | 10 | General Manager | 44 | Chief Scout |
  | 14 | Scout | 46 | Doctor |
  | 16 | Head Coach | 50 | Head Physio |
  | 20 | Assistant Coach | 58 | Recruitment Analyst |
  | 22 | Set Piece Coach | 62 | Head Performance Analyst |
  | 64 | Head of Youth Development | 66 | **Owner** |
  | 70 | **President** | 88 | Technical Director |

  `CanBeOfferedContract` is False for every board member and True for employed staff, but also
  False for some free agents (Guardiola), so it isn't used.
- **Staff detail:** click a row. It shows the photo (facepack, 0.9.3; the DF11 pack has 429 of the
  top 500 staff), the job, club, nation, CA / PA / growth, all role
  ratings, and all 22 attributes in FM's groups (Coaching, Mental, Knowledge, Medical),
  including the ones FM hides for unscouted staff. Clicking the name copies it, and opens
  FM's staff profile when FM's name for the reference matches and FM's report type is
  NonPlayer (`m_nonPlayerPanelRef` / `m_nonPlayerParamName`, the panel FM's own person-click
  handler uses for staff), outside matches and fantasy drafts.

Staff layout (a separate person type in the same person table; index, unique ID, names
and date of birth at the same places as for players). Verified on 43 staff against FM's own
exact values: every attribute matched at exactly one offset.

| Offset | Type | Meaning |
|---|---|---|
| P−0x026 | int16 | staff Current Ability (FM never shows it; CA ≤ PA for every sample) |
| P−0x024 | int16 | staff Potential Ability |
| P−0xEC, P−0xE4, P+0x70 | byte 1–20 | Authority, Working With Youngsters, Adaptability |
| P−0xE3 … P−0xBD | byte 1–100, shown (raw+2)/5 | the other 19 staff attributes (offsets in `StaffData.cs`) |

Nationality (players and staff): the pointer at P+0x68 leads to the nation object; its id (int16 at +0x08) is the nation's database index (FM's DatabaseReferenceField minus 0x0A000000), and its names sit behind the pointers at +0x18 (name, "France"), +0x28 (code, "FRA") and +0x30 (nationality, "French"). Verified 2 Dec 2026: 227 nations, every player and staff member has one. Club (players): the contract pointer at P-0x158 leads to the contract, whose +0x30 points at the club object. The club id (int32 at +0x08) is the club's database index (Man City 434), and the names sit behind +0xC0 ("Manchester City") and +0xC8 ("Man City"). Found by a reverse pointer scan for the Man City squad list, and verified on that 39-man list with 0 false matches among 60 other players: 7,266 clubs, and 13,993 players without a contract (free agents). Staff contracts aren't on the person: the clubs keep them, so there is no staff club filter. The CLUB cell shows the memory club, FM's answer replaces it when it differs, and the first differences are logged ("NFHub club check") to see how loans look.

Extra memory facts used: names at `[[P+0x50]]`/`[[P+0x58]]` (first/last) and `[P+0x40]`
(full), length-prefixed UTF-8; date of birth at P+0x88 (int16 day-of-year, int16 year).
Position ratings order: GK, SW, DL, DC, DR, DM, ML, MC, MR, AML, AMC, AMR, ST, WBL, WBR.

`bootstrap.txt` (plugin folder) remembers one player ID so the database is located
right after a save loads, before any screen is opened.

The first person in FM's data tree (the template for references) is the human manager in every log so far. No
player object exists for a manager, so since 0.10.19 that person is never used to search for the player table
(`PersonData.NotPlayer`); when he appears (a save is loaded) the remembered player is tried at once, but never inside
the 10 s wait after a save switch. Since 1.0.1 the search with a player on screen waits for those 10 s too. The layout
check against FM's screen runs again for every save loaded; once it passed, or another save was loaded in this FM run,
a mismatch means another save's table and starts one new search instead of switching the reader off. A refused re-read
(list under 2 minutes old) is asked for again every 5 s until it is accepted or a new list is there. Before, the search with the manager failed and the 10 s retry wait left
NFHub empty in the Norway save until a player profile was opened. Opening NFHub without a player list retries a
failed search and starts the early start at once (capa.log "NFHub opened without a player list").

Loading another save while FM is running is detected from the session id inside FM's person
references (checked every 30 s and whenever NFHub opens). Since 1.0.1 (`FindTemplate`) the new save's people no longer
have to outnumber the old save's, which stay in FM's data tree after a load (139, unchanged 30 s later): 3 or more
people of a session not seen before, in two looks 2 s or more apart, while the current session's people don't become
more, are the new save; more people than the old save switches at once, as before. A session that was already in the
tree when the current one took over (noted by a look right after it) counts only once it gets 3 more people. The scan
stops at 8,000 nodes and doesn't go below people of retired sessions. **Quick looks (1.0.1, N7):** a save just loaded can start with one or two people in the tree
(22 Dec 2026: 2 as its screen came, 111 at the next look 30 s later; the list was there after about 43 s). Now a look comes 1 s
after NFHub's tab went into a new menu bar (`Game.BarIsNew`, from `HubTab.Build`) and every 2.5 s for 10 s, and 12 quick looks
follow for each unseen session with one or two people. The 30 s timer keeps its own beat beside them (`_timerLook`), and what
counts as proof is unchanged. In the simulated loads the list is there about 16 s after the screen when the people come 1 s after it
(10 s of that is the wait after a switch), 23 s when they come after 8 s; before 29 and 37 s on average, 44 and 51 s at most.
When FM really puts them there isn't known, only that it is less than 30 s. capa.log: "data tree: …". The mod then drops the old save's
table, index, people, references and date, and locates the new save's database again.

**The list is read once a save is on screen (1.0.1, `MayReadList`).** While FM makes a new game its players are in memory
long before the game is: on 18 Dec 2026 the list was read 112 s after FM's start, dated 30 Nov 2024 and without the
12,000 newgens FM makes last. So a found table is read when FM's menu bar shows its tabs (`HubTab.BarShown`, 0.4 to 2 s
after the table in three normal loads, before it in the others). A table found more than 30 s before that is looked for
again first. Without a menu bar (a match): once people of a session were seen, the table is known for 10 s and FM's date isn't
long before the save's first day (`BeforeFirstDay`). The people can be an earlier save's of the same FM run, so for a career made
after another one only the 10 s and that date hold the list back, and on an FM build NFHub doesn't know only the 10 s. With
NFHub open: at once. capa.log: "the player table is found, but FM's menu bar isn't there", with FM's date and the first
day as they stand in memory. Seen on 22 Dec 2026: no menu bar while FM makes the
game, and it is back on the Choose Team screen; the first day is right by then, FM's date still before it (28 Nov 2025). A list that got through all the same is known by its date, from before
the save's first day (see Risers and fallers): no changes, nothing written, no tab set chosen by it (`TabsSavedTick`), and it is read again at
the next open of NFHub, as in a new in-game month (`WantReread` when it is under 2 minutes old).

**When the list's memory is gone (1.0.1, `TableGone`)**, FM is mostly loading another save, whose people reach the data
tree seconds later. Before, the new list was read at once, thrown away when the session was noticed (27 s later on 22 Dec)
and read again. Now the search waits up to 6 s with a look at the tree every 2.5 s, up to 20 s while people of an unknown
session are seen. Once the session is noticed it starts after 1 s instead of 10, if none of the old list could be read any
more. Before the list is read, the tree is looked at once more (`_lookAtBar`). A slow load can still read the list twice (both
right): FM keeps the old save's menu bar until about 1 s before the new one, so that look can come before the new save's
people. If the table only moved,
the list is back about 6 s later than before, about 16 s without a menu bar (a match), and up to 30 s while a few people of
an unknown session are in the tree. Tests (offline, outside the repo): `gatetest` runs the shipped Tick, BootTick, FindTemplate,
NoteSession and MayReadList against made-up tables, people and menu bars (first loads, loads from inside a career, careers
being made, moved tables); `sessiontest` does the tree looks alone.

- **FM's own face (12 Dec 2026, src/HubFace.cs).** User: newgens have a face in FM but none in NFHub. FM27 renders
  newgen faces itself: `FM.UI.NewGenPortraitManager` (cache entries: RequestedID, NewgenAppearanceDescription as a
  string, GameDate; `NewgenResourceGenerationData(string, GameDate)`), reached through FM's image element
  (`SI.UI.Image.SetImage(addressableID, generationData)`). FM's picture is the template `TemplateContainer #PersonPicture`
  > ... > `BindingSetter #newgen-portrait-source` > `BindingVariables #person-portrait` > `SIAspectRatioFitter
  #PersonRatioFitter` > `SIImage #PersonImage`; its binding record `personBind` = {UniqueId, Regenerated,
  IsPersonFemale, Date, NewgenAppearanceDescription{14 fields}} is built by the template from `Person`, a name it looks
  up from its nodes upwards (bridge /bindings, read-only). So NFHub doesn't build the face: when the face pack has no
  photo, the page clones that template (its VisualTreeAsset, taken once per launch from any FM screen showing one)
  under an `SI.Bindable.BindingRoot` bound to `Game.MakeValueScope("NFHubFace-", "Person", reference)`, and FM does
  the rest, for newgens and anyone else without a pack photo. The clone stays at opacity 0 until #PersonImage has a
  texture and the page's name check passed; references off drop it; an NFHub cover takes the clicks; unbind/release
  only in the tick (FaceDropsTick), and a page hidden for 1.5 s lets go. Config `FmFaces`. capa.log: "FM face: ...".

  First in-game run (12 Dec): binding data complete (personBind identical to FM's), but no face: in the clone FM's
  switch elements (BindableSwitchElement, VisibilityType DisplayStyle) keep ALL their cases (#hasImage and
  #DisabledImage; #manager-portrait and #newgen-portrait-source), each with its own #PersonImage, where FM's screens
  hold only the chosen one; NFHub watched the first (unused manager) image. Fix (0.10.23): every SI.UI.Image in the
  clone is watched, the one FM fills (newgen case first) is shown through an NFHub-owned Image ("Shot", texture copied
  by reference, re-set when FM swaps it, cleared before the clone unbinds), the other cases are hidden and the path
  fills the frame. Second run: shown 0.1-0.3 s after binding; FM's id is `newgen_<unique id>`, a 63x63 Texture2D
  first, then 256x256 (same on FM's own screens). SI.UI.Image.RenderTexture / m_renderTexture are addressable
  references, not textures. Confirmed on the player page (newgens) and the staff page (a generated free agent).
  Known issue in 0.10.23: the template was only taken from the FM screen behind NFHub (NFHub covers it, and FM closes
  NFHub when it changes screen), so the first face of a launch needed a person picture on that screen. Fix (0.10.24):
  when that screen has none, `FaceTemplateInMemory` takes FM's loaded UI file named "PersonPicture"
  (`Resources.FindObjectsOfTypeAll(VisualTreeAsset)`; Unity keeps it loaded once a screen used it). Once per launch,
  when the screen gives the template, the log checks that the loaded-files search gives the same one.
  Run 12 Dec (bin 5c356a4c): "check: FM's loaded UI files give the same template (7150 loaded, 1 named
  PersonPicture)" - the same object as the screen's, the only one of that name; Tiago da Silva's face shown after
  0.4 s, no errors. That screen still had a person picture (a 24px list row), so the fallback branch itself didn't run.
  Why it holds anyway: FM's UI preload bundles (fm_Data/StreamingAssets/aa/StandaloneWindows64/
  ui-visualtreeassets_assets_*visualtreeassetpreload.bundle) hold PersonPicture once, in the global group; "7150
  loaded" = global 2007 + gameworld 5143, so FM keeps those groups loaded whatever screens have shown.

- **NFHUB tab colour follows the bar (31 Dec, 1.0.1-dev).** HubTab copied CLUB's text colour once in Build. A tab
  made while a save loads can come before the skin's final bar colours, and stayed near-white on a light bar.
  Now `FollowLook` checks on every tick (0.5 s): the colour most of FM's tabs have (`TabColor`), size and font from
  the last tab, set only when changed; the line under the tab follows too. Log: "NFHUB tab: colour follows FM's
  tabs: #old > #new" (first 10). The late-styling cause is inferred from the log times, not measured. Not yet run in game.
