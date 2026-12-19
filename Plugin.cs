using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;

namespace BuggyLightningRod
{
    /// <summary>
    /// Adds three "Buggy Lightning Rod" items (T1-T3), crafted at the vehicle bay, that only fit
    /// a vehicle's equipment slots. With one fitted, the local player is safe from magnetic
    /// lightning within a radius of that vehicle (bigger radius for higher tiers).
    /// If the mod is removed, the game skips the unknown rod items when loading; nothing else changes.
    /// </summary>
    [BepInPlugin(Guid, "Buggy Lightning Rod", "1.3.1")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.planetcrafter.buggylightningrod";

        internal static ManualLogSource Log;

        static ConfigEntry<bool> _enabled;
        static ConfigEntry<float> _radiusT1;
        static ConfigEntry<float> _radiusT2;
        static ConfigEntry<float> _radiusT3;
        static ConfigEntry<bool> _bypass;
        static ConfigEntry<bool> _magnetarisOnly;
        static ConfigEntry<float> _unlockT1;
        static ConfigEntry<float> _unlockT2;
        static ConfigEntry<float> _unlockT3;

        // The game stores the magnetic field in nT (its labels go nT, Î¼T, mT, T...), so 1 mT = 1,000,000.
        const double NanoTeslaPerMilliTesla = 1_000_000.0;

        /// <summary>Highest tier the current planet's magnetic field has reached (0 = none). Refreshed with the rod scan.</summary>
        static int _maxTierReached;

        /// <summary>True while the local player is inside a rod's safe radius.</summary>
        internal static bool Protected;
        internal static PlayerDamageLightningArea LocalArea;

        static string RodId(int tier) => "BuggyLightningRod" + tier;
        static string SourceId(int tier) => "LightningProtection" + tier;

        static int RodTierOf(string id)
        {
            if (id == null || !id.StartsWith("BuggyLightningRod", StringComparison.Ordinal)) return 0;
            switch (id)
            {
                case "BuggyLightningRod1": return 1;
                case "BuggyLightningRod2": return 2;
                case "BuggyLightningRod3": return 3;
                default: return 0;
            }
        }

        static float RadiusFor(int tier) => tier == 3 ? _radiusT3.Value : tier == 2 ? _radiusT2.Value : _radiusT1.Value;

        static readonly AccessTools.FieldRef<VehicleEquipment, Inventory> VehEquipment =
            AccessTools.FieldRefAccess<VehicleEquipment, Inventory>("_equipment");
        static readonly AccessTools.FieldRef<PlayerDamageLightningArea, HashSet<Collider>> LightningEntered =
            AccessTools.FieldRefAccess<PlayerDamageLightningArea, HashSet<Collider>>("_lightningEntered");
        static readonly AccessTools.FieldRef<PlayerDamageLightningArea, HashSet<Collider>> ProtectedEntered =
            AccessTools.FieldRefAccess<PlayerDamageLightningArea, HashSet<Collider>>("_protectedEntered");
        static readonly Action<PlayerDamageLightningArea> EnterArea =
            AccessTools.MethodDelegate<Action<PlayerDamageLightningArea>>(AccessTools.Method(typeof(PlayerDamageLightningArea), "EnterLightningArea"));
        static readonly Action<PlayerDamageLightningArea> ExitArea =
            AccessTools.MethodDelegate<Action<PlayerDamageLightningArea>>(AccessTools.Method(typeof(PlayerDamageLightningArea), "ExitLightningArea"));

        // Cached rods: vehicle transform + safe radius. Refreshed about once a second.
        static readonly List<(Transform t, float radius)> _rods = new List<(Transform, float)>();
        float _nextRodScan;
        float _nextCheck;
        static Plugin _instance;

        void Awake()
        {
            Log = Logger;
            _instance = this;
            _enabled = Config.Bind("General", "Enabled", true, "Turn the buggy lightning rod on or off.");
            _radiusT1 = Config.Bind("Radius", "Tier1", 8f, "Safe radius in metres with a Buggy Lightning Rod T1 fitted.");
            _radiusT2 = Config.Bind("Radius", "Tier2", 15f, "Safe radius in metres with a Buggy Lightning Rod T2 fitted.");
            _radiusT3 = Config.Bind("Radius", "Tier3", 25f, "Safe radius in metres with a Buggy Lightning Rod T3 fitted.");
            _bypass = Config.Bind("General", "Bypass", false, "If true, every vehicle protects you even with no rod fitted (uses the Tier1 radius).");
            _magnetarisOnly = Config.Bind("Unlock", "MagnetarisOnly", true, "If true, rods only work on Magnetaris (the planet with a magnetic field).");
            _unlockT1 = Config.Bind("Unlock", "Tier1MagneticField_mT", 10f, "Magnetic field (mT) the planet needs before a T1 rod works.");
            _unlockT2 = Config.Bind("Unlock", "Tier2MagneticField_mT", 40f, "Magnetic field (mT) the planet needs before a T2 rod works at full range. Below this it works like the highest tier already reached.");
            _unlockT3 = Config.Bind("Unlock", "Tier3MagneticField_mT", 100f, "Magnetic field (mT) the planet needs before a T3 rod works at full range. Below this it works like the highest tier already reached.");

            Harmony.CreateAndPatchAll(typeof(Patches), Guid);
            Log.LogInfo("Buggy Lightning Rod loaded.");
        }

        void Update()
        {
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.25f;

            PlayerMainController player = null;
            try { player = Managers.GetManager<PlayersManager>()?.GetActivePlayerController(); } catch { }
            if (player == null)
            {
                LocalArea = null;
                Protected = false;
                return;
            }

            if (LocalArea == null || LocalArea.gameObject != player.gameObject && !LocalArea.transform.IsChildOf(player.transform))
            {
                LocalArea = player.GetComponent<PlayerDamageLightningArea>() ?? player.GetComponentInChildren<PlayerDamageLightningArea>();
                Protected = false;
            }
            if (LocalArea == null) return;

            if (Time.time >= _nextRodScan)
            {
                _nextRodScan = Time.time + 1f;
                ScanRods();
            }

            bool now = false;
            if (_enabled.Value)
            {
                Vector3 p = player.transform.position;
                foreach (var (t, radius) in _rods)
                {
                    if (t == null) continue;
                    if ((t.position - p).sqrMagnitude <= radius * radius) { now = true; break; }
                }
            }

            if (now != Protected) SetProtected(now);
        }

        void SetProtected(bool value)
        {
            Protected = value;
            var area = LocalArea;
            bool inStorm = LightningEntered(area).Count > 0;
            bool shelteredByGame = ProtectedEntered(area).Count > 0;

            // Mirror what the game does for its own protected zones (bases, rod buildings).
            if (inStorm && !shelteredByGame)
            {
                if (value) ExitArea(area); // stop the drain
                else EnterArea(area);      // resume the drain
            }

            if (inStorm)
            {
                string msg = value ? "Buggy lightning rod: you are protected" : "Left the buggy lightning rod's range";
                Log.LogInfo(msg);
            }
        }

        // Highest tier allowed by the current planet's magnetic field. 0 = rods do nothing here.
        static int MaxTierReached()
        {
            try
            {
                var planet = Managers.GetManager<PlanetLoader>()?.GetCurrentPlanetData();
                if (planet == null) return 0;
                bool hasMagnetism = planet.units != null && planet.units.Contains(DataConfig.WorldUnitType.MagneticStabilization);
                if (!hasMagnetism) return _magnetarisOnly.Value ? 0 : 3;

                var unit = Managers.GetManager<WorldUnitsHandler>()?.GetUnit(DataConfig.WorldUnitType.MagneticStabilization, planet.GetPlanetId());
                if (unit == null) return 0;
                double mT = unit.GetValue() / NanoTeslaPerMilliTesla;
                if (mT >= _unlockT3.Value) return 3;
                if (mT >= _unlockT2.Value) return 2;
                if (mT >= _unlockT1.Value) return 1;
                return 0;
            }
            catch { return 0; }
        }

        static float UnlockMilliTesla(int tier) => tier == 3 ? _unlockT3.Value : tier == 2 ? _unlockT2.Value : _unlockT1.Value;

        // Magnetaris, taken from the lightning chip (which unlocks there); fallback: the planet with a magnetic field.
        static List<PlanetData> MagnetarisPlanets(GroupDataItem src)
        {
            var list = new List<PlanetData>();
            if (src.unlockInPlanets != null)
                foreach (var p in src.unlockInPlanets)
                    if (p != null && p.units != null && p.units.Contains(DataConfig.WorldUnitType.MagneticStabilization)) list.Add(p);
            if (list.Count == 0)
                foreach (var p in Resources.FindObjectsOfTypeAll<PlanetData>())
                    if (p != null && p.units != null && p.units.Contains(DataConfig.WorldUnitType.MagneticStabilization) && !list.Contains(p)) list.Add(p);
            if (list.Count == 0) Log.LogWarning("Could not find Magnetaris; rods would unlock on the starting planet.");
            return list;
        }

        void ScanRods()
        {
            _rods.Clear();
            int reached = MaxTierReached();
            if (reached != _maxTierReached)
            {
                Log.LogInfo("Buggy lightning rod: magnetic field allows up to tier " + reached);
                _maxTierReached = reached;
            }
            if (reached == 0) return;
            VehicleEquipment[] vehicles;
            try { vehicles = FindObjectsByType<VehicleEquipment>(FindObjectsSortMode.None); }
            catch { return; }

            foreach (var v in vehicles)
            {
                if (v == null) continue;
                int tier = 0;
                try
                {
                    var inv = VehEquipment(v);
                    if (inv != null)
                        foreach (var wo in inv.GetInsideWorldObjects())
                            tier = Math.Max(tier, RodTierOf(wo?.GetGroup()?.GetId()));
                }
                catch { }

                if (tier == 0 && _bypass.Value) tier = 1;
                if (tier == 0) continue;
                tier = Math.Min(tier, reached); // e.g. a T3 rod at 150 mT works as T2
                _rods.Add((v.transform, RadiusFor(tier)));
            }
        }

        // Icon = the game's lightning chip with the vehicle-chip cog added (PNG next to the DLL).
        static Sprite LoadIcon(string id)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
                string path = System.IO.Path.Combine(dir, id + ".png");
                if (!System.IO.File.Exists(path)) { Log.LogWarning("Icon missing: " + path); return null; }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.LoadImage(System.IO.File.ReadAllBytes(path));
                tex.name = id;
                var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 64f); // same pixels-per-unit as the game's icons
                sprite.name = id;
                return sprite;
            }
            catch (Exception e)
            {
                Log.LogWarning("Could not load icon for " + id + ": " + e.Message);
                return null;
            }
        }

        // Recipes in the style of the game's buggy upgrades (next tier = 2x previous + extras):
        //   T1: T1 lightning protection, Super Alloy, Silicon
        //   T2: T1 rod, Neodymium magnets, T1 rod, Quantum Magnetar
        //   T3: T2 rod, Neodymium super magnets, T2 rod, Magnetar energy cell, Super Alloy Rod
        // (rod, extra, rod, extra... as the user asked)
        static readonly string[][] Recipes =
        {
            null,
            new[] { "LightningProtection1", "Alloy", "Silicon" },
            new[] { "BuggyLightningRod1", "Magnets1", "BuggyLightningRod1", "MagnetarQuantic" },
            new[] { "BuggyLightningRod2", "Magnets2", "BuggyLightningRod2", "MagnetarEnergyCell", "Rod-alloy" },
        };

        // Returns null (so the caller falls back to the chip's recipe) if any ingredient is missing.
        static List<GroupDataItem> BuildRecipe(List<GroupData> groups, int tier)
        {
            var list = new List<GroupDataItem>();
            foreach (var ingId in Recipes[tier])
            {
                var g = groups.Find(x => x != null && x.id == ingId) as GroupDataItem;
                if (g == null)
                {
                    Log.LogWarning("Recipe ingredient " + ingId + " not found; " + RodId(tier) + " uses the lightning chip recipe instead.");
                    return null;
                }
                list.Add(g);
            }
            return list;
        }

        // "an 8 m" / "an 11 m" / "an 18 m" but "a 10 m" / "a 25 m" (for custom radii in the config).
        static bool StartsWithVowelSound(string number) =>
            number.StartsWith("8") || number == "11" || number == "18" || number.StartsWith("11") && number.Length == 5 || number.StartsWith("18") && number.Length == 5;

        static class Patches
        {
            // ---- New items ----

            // Add the three rods to the game's item list, cloned from the matching lightning chip
            // (unlocked by Magnetaris magnetic field) but crafted at the vehicle bay and vehicle-only.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(StaticDataHandler), "LoadStaticData")]
            static void LoadStaticDataPrefix(List<GroupData> ___groupsData)
            {
                for (int tier = 1; tier <= 3; tier++)
                {
                    string id = RodId(tier);
                    if (___groupsData.Exists(g => g != null && g.id == id)) continue;

                    var src = ___groupsData.Find(g => g != null && g.id == SourceId(tier)) as GroupDataItem;
                    if (src == null)
                    {
                        Log.LogWarning("Could not find " + SourceId(tier) + "; " + id + " not added.");
                        continue;
                    }

                    var item = UnityEngine.Object.Instantiate(src);
                    item.name = id;
                    item.id = id;
                    item.craftableInList = new List<DataConfig.CraftableIn> { DataConfig.CraftableIn.CraftVehicleT1 };
                    item.itemCategory = DataConfig.ItemCategory.Equipment;
                    item.itemSubCategory = DataConfig.ItemSubCategory.VehicleEquipment; // player can't wear it; vehicles can
                    item.equipableType = DataConfig.EquipableType.LightningProtection; // one rod per vehicle
                    item.recipeIngredients = BuildRecipe(___groupsData, tier) ?? new List<GroupDataItem>(src.recipeIngredients);
                    // Unlock through the game's own system: a Magnetaris magnetic-field level, like the
                    // game's lightning chips. This also puts the rods in the terraformation unlock list.
                    // The game stores magnetism in nT, so mT x 1,000,000.
                    item.terraformStageUnlock = null;
                    item.unlockingWorldUnit = DataConfig.WorldUnitType.MagneticStabilization;
                    item.unlockingValue = (float)(UnlockMilliTesla(tier) * NanoTeslaPerMilliTesla);
                    item.unlockInPlanets = MagnetarisPlanets(src);
                    var icon = LoadIcon(id);
                    if (icon != null) item.icon = icon;
                    item.hideInCrafter = false;
                    item.unlocksGroup = null;
                    item.tradeValue = 0;
                    ___groupsData.Add(item);
                    Log.LogInfo("Added item " + id);
                }
            }

            // Names and descriptions (English text used for every language).
            [HarmonyPostfix]
            [HarmonyPatch(typeof(Localization), "LoadLocalization")]
            static void LocalizationPostfix(Dictionary<string, Dictionary<string, string>> ___localizationDictionary)
            {
                if (___localizationDictionary == null) return;
                foreach (var dict in ___localizationDictionary.Values)
                {
                    if (dict == null) continue;
                    for (int tier = 1; tier <= 3; tier++)
                    {
                        dict["GROUP_NAME_" + RodId(tier)] = "Vehicle - T" + tier + " Lightning Rod";
                        string r = RadiusFor(tier).ToString("0");
                        dict["GROUP_DESC_" + RodId(tier)] = tier == 1
                            ? "Adds lightning protection within " + (StartsWithVowelSound(r) ? "an " : "a ") + r + " m radius"
                            : "Increases the lightning protection radius to " + r + " m";
                    }
                }
            }

            // Make sure vehicle equipment slots accept the rods.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(InventoryAuthorizedGroups), nameof(InventoryAuthorizedGroups.GetAuthorizedGroups))]
            static void AuthorizedGroupsPostfix(HashSet<Group> __result)
            {
                if (__result == null || __result.Count == 0) return;
                var rod1 = GroupsHandler.GetGroupViaId(RodId(1));
                if (rod1 == null || __result.Contains(rod1)) return;

                bool isVehicleEquipment = false;
                foreach (var g in __result)
                    if (g is GroupItem gi && gi.GetItemSubCategory() == DataConfig.ItemSubCategory.VehicleEquipment && RodTierOf(gi.id) == 0)
                    { isVehicleEquipment = true; break; }
                if (!isVehicleEquipment) return;

                for (int tier = 1; tier <= 3; tier++)
                {
                    var g = GroupsHandler.GetGroupViaId(RodId(tier));
                    if (g != null) __result.Add(g);
                }
            }

            // ---- Lightning protection ----

            // Entering a storm while already beside a rod: don't start the drain.
            [HarmonyPrefix]
            [HarmonyPatch(typeof(PlayerDamageLightningArea), "EnterLightningArea")]
            static bool EnterPrefix(PlayerDamageLightningArea __instance)
            {
                if (Protected && __instance == LocalArea && _enabled.Value)
                {
                    return false;
                }
                return true;
            }

            // Other game code (build checks, UI) asks this; report "not in danger" while protected.
            [HarmonyPostfix]
            [HarmonyPatch(typeof(PlayerDamageLightningArea), nameof(PlayerDamageLightningArea.GetIsInsideLightningDamageArea))]
            static void InsidePostfix(PlayerDamageLightningArea __instance, ref bool __result)
            {
                if (__result && Protected && __instance == LocalArea && _enabled.Value) __result = false;
            }
        }
    }
}
