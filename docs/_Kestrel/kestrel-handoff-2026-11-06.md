# NSS-Kestrel: chat handoff (2026-11-06)
 
Paste this into a new chat to continue. Project: **NSS-Kestrel**, an HRP fork of **Goobstation** (SS14).
 
## Setup & standing rules
 
- **Repo:** `D:\SS14\NSS-Kestrel`
- **Packaged server:** `D:\SS14\KestrelServer`. It runs its *own copy* of `Resources`, and a rebuild overwrites it from the repo.
- **Data / DB / config:** `D:\SS14\KestrelData`. Holds `kestrel.db`, `preferences.db`, `server_config.toml`, mapping saves in `Maps\_Kestrel\` and autosaves in `Autosaves\`.
- **Start script:** `D:\SS14\StartKestrel.bat`. Server logs only go to the console window; save one with `StartKestrel.bat > log.txt 2>&1`.
- **YAML is read only at server start.** A full restart is needed, not `restartroundnow`.
- **Rules:**
  - Interview the user (multiple-choice questions) before building.
  - Never edit RobustToolbox without approval.
  - No git commits or pushes without explicit approval. Nothing has been committed yet.
  - New work goes in `_Kestrel` folders; edits to Goob files are marked `# Kestrel`.
  - Explain code so the user can replicate it. "Tell me how" means explain only.
  - Verify device files after writing, because Rider can revert them.
  - Apply fixes to **both** the repo and `KestrelServer` when the server is affected.
- **Nothing here has been compiled by Claude.** The user builds in Rider and pastes errors.
## Completed this chat
 
### Sentencing console (Aurora-style)
- **Files:** `KestrelComputerSentencing` and its board, the printed `KestrelSentencingReport`, and 51 regulations `KestrelRegulation101…311` with codes CR-xxx (in `_Kestrel/Sentencing/regulations.yml`).
- **Verdicts:** brig (minutes, or hold-until-transfer at 60+) or fine. The verdict writes to the criminal record and prints a report; using the report on a brig timer starts the timer.
- **Access:** Security, Internal Affairs and the Captain can open it. Only **Security** can sentence.
### Persistence, stage 1: convictions carry over between rounds
- **Storage:** a separate `kestrel.db` (SQLite, in `KestrelData`), with tables `characters`, `convictions`, `audit`, `accounts`, `transactions` and `salary_periods`. Schema v3, which upgrades itself.
- **Tracking:** characters are tracked by Goob profile id, so renames follow the character. Priors are added to the criminal record as `[Prior, round N, date] …`.
- **When it saves:** at round end (`endround` **and** `restartroundnow`). A crash loses that round.
- **Antagonists:** anyone who was an antagonist at any point in the round gets nothing saved, including crimes from before they turned.
- **Records tab** on the sentencing console: the Captain or IAA can expunge **Low** severity convictions; Medium and High are admin only. Expunging keeps the row and adds an audit entry.
- **Access level:** now `IAA` (Starlight port, see below). The old `InternalAffairs` access was removed.
- **Admin commands:** `kestrelrecords <player>`, `kestrelexpunge <id> <reason>`.
### Persistence, stage 2: banking (Frontier ATM port, AGPL credited)
- **ATMs:** `KestrelComputerAtm` and `KestrelComputerAtmWallmount`, with CC0 sprites. They use an **inserted ID card** and an optional 4-digit PIN (3 wrong tries eject the card). Withdraw and deposit use the `Credit` stack.
- **Accounts:** one per saved character, starting at 500. Temporary accounts (see below) are never saved.
- **Fines** come out of the account immediately (debt is allowed) and go into the station **cargo** budget.
- **Weekly real-time salary:**
  - The week runs from Monday 00:00 UTC.
  - Each character is paid once per week, for the best-paid job they worked a **qualifying 60-minute shift** in. A later, better-paid shift tops it up.
  - Missed weeks aren't back-paid.
  - The "Payday" chat message arrives at round end.
  - Amounts: `_Kestrel/Bank/pay_scale.yml` (Captain 6000, heads 4500, officer 2800, Passenger 800…). The user wanted officer 2000 and Captain 11000; they can edit this.
  - Per-job **starting** balances were explained but **not added**; the code change is still needed.
- **Antagonists:** an antagonist's whole round of banking is rolled back. So is **anything an antagonist did at the bank console**, tracked by the operator's mind.
- **Bank administration console** `KestrelComputerBankConsole` (Captain, HoP, IAA):
  - Insert an ID to see the account number, balance and last 20 transactions.
  - Open a **temporary account** on a card with none.
  - Add or remove funds, from or to a **department budget**, **another crew account**, or **Central Command** (Captain only). A reason is required.
  - **Suspend** an account: no ATM use and no salary; fines still apply. Suspensions persist between rounds.
- **Central Command account:** profile 0 in the DB. Admins manage it.
- **Admin commands:** `bank <player>`, `bankstatus` (live view of the round), `bankadjust <profile> <amt> <reason>`, `banksuspend <profile> on|off <reason>`, `ccbalance`, `ccadjust <amt> <reason>`, `payreset <profile|all>`. "Profile id" is Goob's per-character DB id, shown by `bank` and `bankstatus`.
- **Known issue:** an antagonist can withdraw cash and hand it to a non-antagonist. The antagonist's withdrawal is rolled back at round end, but the other player's deposit stays, so money is duplicated. It's visible in the admin log.
### Priced vending
- **Machines:** 23 `KestrelVendingMachine<name>` variants with the suffix "Priced": cigarettes 15, coffee 4, soft drinks 5, snacks 6, games 25.
- **Price list:** `_Kestrel/Vending/prices.yml`.
- **Paying:** cash in the machine's slot first, then the buyer's ID card account (works from the PDA). Suspended accounts can't pay by card. Sales go to the **Service** budget.
- **Goob files touched (marked):** `SharedVendingMachineSystem.cs` (purchase hook; `TryEjectVendorItem` now returns bool), `VendingMachineMenu.xaml.cs` (shows prices) and `VendingMachineBoundUserInterface.cs` (priced machines aren't predicted).
### Fixes & small changes
- **Build fixes:**
  - The coat rack handlers needed `ref`.
  - A lambda used a `ref` parameter (`OnExpunge`).
  - Analyzer error RA0002 on the cargo `Accounts` field.
  - Static `Loc` in the command helpers.
- **Brigmedic:**
  - The job is hidden and whitelist-only.
  - `LockerBrigmedicFilled` no longer fills.
  - `migration.yml` has `LockerBrigmedicFilled: null`.
  - The user wants it deleted entirely; that was **tabled** (see below).
- **Round-start crash loop fixes,** in both the repo and `KestrelServer`:
  - The commented-out `FillLockerBrigmedic` was still referenced.
  - `StunBaton` was corrected to `Stunbaton`.
  - Bad one-space indentation in the server copy of `Catalog/Fills/Lockers/security.yml`.
- **Security cadet locker** (`_Kestrel/Catalog/Fills/Lockers/security.yml`): the line `- id: ClothingHeadsetSecurity, Goob, …` was commented out, because the commas made it an invalid id.
- **Map pool:** Kestrel was **removed** from `Maps/Pools/default.yml` (in both folders) because the map isn't ready. Test it with `forcemap Kestrel` and then `restartroundnow`.
- **Aurora rubber floor** `FloorKestrelRubber`: tile, art, floor-tile item and stack, locale and attribution are all in the repo. Search "rubber floor" in the mapping tile menu.
- **Explained only, no code:**
  - How arrivals works: terminal (cvar `shuttle.arrivals_map`), shuttle (`StationArrivals.shuttlePath` in the gameMap), and docking to the largest grid.
  - **Bug found:** the automatic arrivals run doesn't pass the `DockArrivals` tag, so the shuttle can dock at any free airlock. A one-line fix in `ArrivalsSystem.cs` was offered and not done.
  - The shuttle needs a powered `MachineFTLDriveAutomated`, or its 90-second FTL cooldown makes it miss departures.
  - Save the shuttle with `savegrid`.
  - Remove the `BecomesStation` component that comes with Goob's arrivals shuttle template.
### Internal Affairs Agent: Starlight port (2026-11-07)
- **Old Kestrel IAA purged:** job `InternalAffairsAgent`, access `InternalAffairs`, its locale and its spawner. The four old files are now empty stubs; `D:\SS14\purge_old_iaa.bat` deletes them from both folders.
- **New (ported from ss14Starlight, CC-BY-SA sprites credited in each meta.json):** job `IAA` in `_Kestrel/Jobs/iaa.yml`; access `IAA` in `_Kestrel/Access/iaa.yml` (in no access group); gear in `_Kestrel/Entities/IAA/iaa_items.yml` (`IAAIDCard`, `IAAPDA`, `ClothingHeadsetIAA`, `RubberStampIAA`, `BriefcaseIAAFilled`, `LockerIAA`/`LockerIAAFilled`, `SignIAA`, `DefaultStationBeaconIAA`, `SpawnPointIAA`); locale in `_Kestrel/job/iaa.ftl`; sprites in `Textures/_Kestrel/...iaa_*.rsi`.
- **Job:** needs 10h Command and 10h Security playtime, gets a mindshield, and has IAA, Brig, Maintenance and Genpop access. It's in the Command department.
- **Adapted for Goob:** no roleType/rules fields or Iterator trait; Security and Common radio keys; plain clipboard; only loadout groups Kestrel has.
- **Repointed to `IAA`:** the sentencing and bank consoles (YAML and C#) and `pay_scale.yml`.
- **Still to do:** add `IAA` to the Kestrel gameMap's `availableJobs`, map a `SpawnPointIAA`, rebuild and test.
## Map status (important)
- **What loads:** the gameMap `Kestrel` (in `_Kestrel/Maps/kestrel.yml`) loads `mapPath: /Maps/_Kestrel/kestrel_wip.yml` from **Resources**. That file is an old version from Oct 30.
- **The user's current work** is in `KestrelData\Maps\_Kestrel\kestrel.yml` (1.5 MB, latest). It needs copying into `Resources/Maps/_Kestrel/` in both folders, with `mapPath` updated. **Not done yet.**
- **Problems found in the autosave:**
  - **Possessed bar stool:** the `StoolBar` at **(-9.5, 2.5)** holds the mind of **Khazrr Rirrikvahrir**. Delete it, place a fresh stool and save.
  - **22 dead `DeviceNetwork` links:** mostly old multitools (harmless).
  - **Three firelocks at Y -2.5 (X -9.5 to -11.5)** lost their alarm and need relinking.
## Tabled / not started
- **Delete the Brigmedic entirely.** It's referenced in ~100 files and 31 Goob maps. Needs decisions:
  - **Scope:** the job only, or every Brigmedic-branded item too.
  - **Map items:** become their nearest equivalents (via `migration.yml`), or are simply removed.
  - **Sprites:** keep or delete.
- **Aurora decals:**
  - **Floor decals:** 178 images and 429 mappable types. The core is `decals.dmi` with 79 images, plus the SCC, Sol and ox floor logos.
  - **Blood and oil:** in `blood.dmi`. The useful ones are `mfloor1-7`, `mgibbl1-5` and `drip 1-5`, as tintable decals.
  - **Licence:** CC-BY-SA 3.0, credited in `attributions.yml`.
- **Per-job starting balance** (`openingBalances` in the pay scale).
- **Arrivals `DockArrivals` priority fix**, plus building the Kestrel arrivals shuttle and terminal.
- **Earlier tabled items:**
  - Aurora 2019 security uniforms (with a white-shirt variant).
  - Z-levels (plan and feasibility done).
  - Goobcoins: recommended disabling via `servercurrency` cvars.
  - Status display safety tools.
  - Security recolour housekeeping (912 files still uncommitted).
  - The "(Aurora)" floor rename question.
- **Map work ahead:** arrivals, departures, ERT, off-station ships. Then put Kestrel back in the pool (Kestrel-only eventually).
- **Testing:** the full test plan for sentencing, persistence, banking, the bank console and vending is still mostly unrun.
 
