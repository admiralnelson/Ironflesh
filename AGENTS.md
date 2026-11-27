# Agent guide: Ironflesh

Ironflesh is a Bannerlord 1.5.7 mod for Warband-style asymmetric HP. Read `docs/DESIGN.md` first: every
design claim there cites decompiled code. `docs/PLAN.md` lists the next steps.

## Where the game knowledge lives

The sibling repo `D:\Reverse Engineer\Bannerlord-RE` indexes the game. Its MCP server **`bannerlord-re`**
answers questions about game code and XML: `search_symbols`, `source`, `callers`, `callees`, `hierarchy`,
`type_info`, `entity`, `where_attribute`, `sql`. Use it, or grep, before guessing an API.

- Decompiled game C#: `D:\Reverse Engineer\Bannerlord-RE\out\decompiled\<Assembly>\...`
- Decompiled Dell'Arte Della Guerra DLLs (single file per assembly):
  `D:\Reverse Engineer\Bannerlord-RE\out\decompiled-mods\DellarteDellaGuerra\*.cs`. DADG is not in the
  catalog database, so grep these files.
- Game: `D:\steam\steamapps\common\Mount & Blade II Bannerlord`. DADG XML:
  `...\Modules\DellarteDellaGuerra\ModuleData`.
- Warband reference data: `D:\steam\steamapps\common\MountBlade Warband\Modules\Native\troops.txt`, `skills.txt`.
- Model for a csproj: `D:\Reverse Engineer\Bannerlord-RE\src\Brd.ModTools\Brd.ModTools.csproj`, which targets
  net472, uses `GameDir` / `BANNERLORD_DIR`, and has `Private=false` references. It lacks
  `TaleWorlds.CampaignSystem.dll`, which Ironflesh needs.

## Rules

- Write code, comments, docs and commit messages in English.
- **Never modify** the game folder, the workshop folder, DADG files, or anything in Bannerlord-RE's `out/`. The
  module is deployed by copying the build output into `Modules\Ironflesh`, which is our own folder.
- **Never commit** decompiled code, game assets, `bin/` or `obj/`. Short `file:line` citations in docs are fine.
- Chain models: a replacement model must forward everything it does not change to `BaseModel`. Register in
  `OnGameStart` so Ironflesh wraps whatever DADG registered.
- Keep the formula constants in one place so they can be tuned (later through MCM, optional).
- Mark anything not checked against code or in game as unverified.
