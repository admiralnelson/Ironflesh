# Ironflesh

A Mount & Blade II: Bannerlord (v1.5.7) mod that replaces the flat 100 HP everyone gets with Warband-style
asymmetric HP. A peasant has about 40-45 HP, a levy about 45-55, an elite knight about 75-85, and a maxed hero
about 95-120.

The name comes from Warband's Ironflesh skill, which added 2 HP per point.

Status: design only. No code yet. See:

- [docs/DESIGN.md](docs/DESIGN.md): how HP works in vanilla and in Dell'Arte Della Guerra, the formula, the list of
  places that assume 100 HP, and a C# sketch.
- [docs/PLAN.md](docs/PLAN.md): implementation steps and test checklist.

## Formula in short

- **Troops:** `clamp(36 + 0.6 × Level + bestMelee / 8, 35, 90)`. Here `bestMelee` is the highest of OneHanded,
  TwoHanded and Polearm.
- **Heroes:** `35 + 3×Vigor + Endurance + (0.8 × bestMelee + 0.2 × Leadership) / 15`. Half of the vanilla HP
  perks are added on top, with a cap of 130.
- Athletics does not count.
- A hero is wounded at 20% of max HP instead of a flat 20.

## Target setup

- Bannerlord 1.5.7 (Steam, `D:\steam\steamapps\common\Mount & Blade II Bannerlord`)
- Dell'Arte Della Guerra (DADG) v0.1.0 beta. It changes damage and armour, not HP. Ironflesh has to chain with
  its models.
