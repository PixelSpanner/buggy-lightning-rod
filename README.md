# Buggy Lightning Rod

A BepInEx mod for **The Planet Crafter** that adds three craftable vehicle chips:
**Vehicle - T1 / T2 / T3 Lightning Rod**. Fit one in a vehicle's equipment and you're safe
from Magnetaris lightning near it (8 m / 15 m / 25 m).

> Fan-made. Not affiliated with or endorsed by Miju Games. The three rod icons are edited
> from the game's own vehicle module icon.

## In game

- Magnetaris only. Each rod unlocks when the planet's magnetic field reaches its level:
  **T1 10 mT, T2 40 mT, T3 100 mT**. They appear in the game's own unlock list.
- Craft them at the vehicle bay. T2 needs T1 rods, T3 needs T2 rods. One rod per vehicle.
- Until a tier's level is reached, a higher rod works like the best tier you've reached.
- Multiplayer: everyone in the game needs the mod.
- Removing the mod: delete its folder. Saves still load; only the rods disappear.
- Settings: `BepInEx\config\local.planetcrafter.buggylightningrod.cfg` (appears after the first launch).

## Install

1. Install **BepInEx 5 (x64)** into the game folder, start the game once, then quit.
2. Download the zip from this repo's **Releases** page.
3. Steam → right-click The Planet Crafter → Manage → Browse local files, and copy the zip's
   `BepInEx` folder into the game folder (merge folders).
4. Start the game from Steam.

## Build it yourself

Needs the **.NET 8 SDK**. Run `dotnet build -c Release`; it builds and copies the mod into your game.
Game not in the default Steam folder? Create `local.props` next to the `.csproj`:

```xml
<Project>
  <PropertyGroup>
    <GameDir>D:\SteamLibrary\steamapps\common\The Planet Crafter</GameDir>
  </PropertyGroup>
</Project>
```

## Credits

Made by PixelSpanner with the assistance of [Claude Code](https://claude.com/claude-code), Anthropic's AI coding assistant.

## Licence

MIT. See [LICENSE](LICENSE).
