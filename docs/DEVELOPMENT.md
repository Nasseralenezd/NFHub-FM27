# NFHub for FM27: developer notes

How the mod reads the game, how each feature works, and what was checked. For players, see the [README](../README.md).

BepInEx 6 (IL2CPP) plugin for Football Manager 27 that shows players' true
**Current Ability** and **Potential Ability**.

- **Player profile:** CA / PA tiles in the header (next to the ability stars when
  Jonukas Skin Enhanced is installed).
- **Click PA** (or press **Ctrl+F6**): projected attributes at PA. This is an estimate,
  because FM doesn't store future attributes. It also lists hidden attributes. From age 28
  it projects no growth (see "Growth stops at 28" under NFHub).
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
  so use NFHub for a true top list over everyone. Config `SortByTrueValues = false` leaves
  sorting to FM.

## Install

1. Get the latest release from the [Releases page](https://github.com/Nasseralenezd/NFHub-FM27/releases/latest).
2. No BepInEx yet? Unzip `BepInEx-6-be791-for-FM27.zip` into the FM27 game folder (next to `fm.exe`).
3. Unzip `FM27CAPA-<version>.zip` into the game folder too: it puts the mod at `BepInEx\plugins\FM27CAPA\FM27CAPA.dll`.
4. Start FM (the first start with BepInEx takes a few minutes longer). `README - FM27CAPA.txt` in the zip explains the rest.

Made on FM27 27.1.1 (Steam, Windows). The mod only reads the game; it never changes a save.

**Updates (0.10.9, `src/Updater.cs`).** When FM starts, the mod reads this repo's latest release from its release page (`/releases/latest` redirects to the tag; 0.10.11: not GitHub's API, whose 60 requests an hour per connection ran out)
(config `[Update] CheckForUpdates`; NFHub's refresh button asks at any time). A newer `FM27CAPA.dll` is downloaded,
checked (the SHA-256 in the release's `FM27CAPA.dll.sha256`, size, assembly name) and put in place: Windows lets the loaded DLL be renamed but not
overwritten, so it becomes `FM27CAPA.dll.old` (deleted at the next start) and the new file takes its name. A note at the
top right of FM's screen, a gold dot on the NFHUB tab and a line in NFHub say "restart the game to install it".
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
  - PLAYERS / STAFF / CLUB and ROWS as the skin's underlined tabs, FILTERS and Done as FM's blue button
  - active filters as blue felt-tip chips, and six presets next to them on the main screen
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
    (`_clubRetries`, `_noJob` "no job" verdict after them). The lookup's FM requests are released once it is answered.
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
    (`MemReader.ByIndex` / `StaffByIndex`, and the pitch dot picked in it). A page no longer found leaves the tab on its list.
  - **NFHub closed and opened:** Close saves the shown tab the same way, so the next open comes back on its page (before
    0.10.20 every open showed the results). Another save: every tab forgets its page, place and marked row (filters stay).
  - **FM's NFHUB button** (player / staff profile): a tab already on that person (Index, Uid as a check) comes to the
    front: the shown tab if it is one, else the one left last (`ViewTab.Used`), never on a filter screen left open there.
    Else the person gets a new tab, so the shown list stays. The shown tab takes him when it has nothing to lose (no page
    open, no filter, and the matching mode: PLAYERS for a player, STAFF for staff; never a CLUB / NATION list) or when
    all 8 are in use.
  - Not kept: the scroll inside a player / staff page (one scroll view each, shared), tabs across FM restarts. A VALUE
    sort still goes back to page 1 when FM's last values come in (as before tabs).
  - capa.log "NFHub view tab:" (switch, new, close), and "NFHub view tab N: M matches" for the tab's query.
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
  off), the page is back; anything changed, the new list shows. A tab switch, NFHub's Close and FM's NFHUB button only
  hide it (`CloseFilterPanel`). It has four columns:
  - **Basics:** age, CA and PA ranges; growth (PA−CA) minimum (players 28+ count as 0); preferred
    foot (left, right, or either = both feet 15+, as the player detail says); **FM underrates** (true
    PA minus the PA FM's scouts believe, at least N; players under 28 only); presets (Wonderkids =
    age ≤ 21 and true PA 160+, Hidden gems, Best now, FM underrates, Two-footed, Contract ending,
    Transfer listed, Loan listed, Pro youngsters, Reliable, Reset); since 0.9.6 also **Free agents only**
    and **Contract ends within** (CLUB · CONTRACT); since 0.9.22 **PERSONALITY** (below). The
    column scrolls when the screen is short.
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
    Th.Fm's blue on light paper), the **Newgens only** switch (FILTERS, AGE · ABILITY; chip "Newgens"), the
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
    2,000 highest PA first"). The order is FM's view: "No information from agent" players go last. The log says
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
  when a save loads, but this byte alone is read again (about 0.2 s, off the main thread) when NFHub opens and
  when the filter is switched on, at most once a minute (15 s for the toggle): capa.log "mem: listings read
  again". The player detail shows FM's own LOAN STATUS ("Listed") and logs "NFHub loan-list check: N of M agree".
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
  "(FM's text box saw the key first, N frame(s) before NFHub)" - the game run of the fix logged the second
  one three of three times, at 0 frames. Why (Unity 6000.3 source, KeyboardTextEditor): Esc on KeyDown, while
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
- **Typing doesn't trigger FM's shortcuts** (0.9.3; before, "H" in the name box opened FMPedia).
  NFHub blocks what FM's own edit boxes block (native disassembly):
  - FM's boxes call `InputManager.OnExclusiveInputBegin/End` (`BindableEditBox.OnEditStarted` /
    `OnEditEnded`). In `GameInputManager` that blocks or unblocks the action maps in
    `m_actionMapsToDisableOnExclusiveInput`: "GameWorld", where FMPedia and the page shortcuts live,
    and "Navigation". FM does this under one shared key and flag.
  - NFHub must not share that switch, because its End would clear an FM box's block, and FM's End
    would clear NFHub's. So while NFHub's name box or the filter screen's FIND box has the focus, NFHub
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
        check of the list's team, running, or kept once FM confirmed the team in this open (before that the list's
        team may be the other job's remembered one: `ListOwnInfo`). A new save starts every team over.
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
      - It follows the team, FM's date and the page's check every 0.5 s without a new query.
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
        Confrontational. No sample had Temperament 1-2, so Outspoken there is a guess. Harness: the real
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
  FM's name for the reference matches the memory record. Otherwise they are hidden and
  person references are switched off.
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
    is kept per words (`_ptSortByText`, first answer), so a code's order always follows its words. Loans (after the user's tests, 11 Dec): a loanee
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
    `_ptSortOf`, the row sorted by his code; the background asks skip the manager's own loanees (all loanees while no club is known). History: the first build showed "Out On
    Loan" for every loanee and sorted him there; ef565357 (cd4bb71) showed FM's "Out On Loan" for the manager's own
    loanees and let it name only a code held only by loanees (`_ptLoanOnly`, gone). A row whose FM
    answer (shown) differs from memory's words sorts by FM's answer (`_ptSortOf`, at the words' order as other rows
    get it); a new in-game date drops those (also before a sort: `EnsurePlayKeys` checks the date) and sorts again. Waiting answers are dropped on a new in-game date and on close. Once every code has
    words (or nothing is left to ask: tries used up, nobody left to ask, 150 asks) the background look runs every
    30 s instead of 2 s; every 5 s while FM's references or the self-test aren't ready.
  - Sort (the user: "also i can sort the playing time column"): `SortKey.Playing`, FM's order (`SortValue` per
    code, else `PtSortSeed` by words: Star Player 24, Important 23, Regular Starter 22, First-Choice Goalkeeper 21,
    Squad Player 20, Impact Sub 19, Cup / Domestic / Continental Cup Goalkeeper 17 / 16 / 15, Fringe Player 13,
    Backup 11, Breakthrough Prospect 10, Future Prospect 9, Youngster 7, Emergency Backup 6, Surplus to
    Requirements 3, Out On Loan 2 - `FullContract.PossiblePlayingTimes` of the Chelsea squad via the bridge); highest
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
(`PersonData.NotPlayer`); when he appears (a save is loaded) the remembered player is tried at once, but never
inside the 10 s wait after a save switch. Before, the search with the manager failed and the 10 s retry wait left
NFHub empty in the Norway save until a player profile was opened. Opening NFHub without a player list retries a
failed search and starts the early start at once (capa.log "NFHub opened without a player list").

Loading another save while FM is running is detected from the session id inside FM's person
references (checked every 30 s and whenever NFHub opens). The mod then drops the old save's
table, index, people, references and date, and locates the new save's database again.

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
