using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    public static partial class Checks
    {
        /// <summary>One recipe that is marked as off in a list where the game doesn't go by that mark.</summary>
        public class SwitchedOffRecipe
        {
            /// <summary>The game's list it is in ("SmithingRecipes", "BarrelRecipes"...).</summary>
            public string List;
            /// <summary>The recipe's own name, when it has one ("somemod:ring").</summary>
            public string Name;
            /// <summary>What it makes ("somemod:ring"), when that can be read.</summary>
            public string Makes;
            /// <summary>The mod it most likely belongs to: the first of its name's and its output's domains that isn't the game's.</summary>
            public string Owner;
        }

        /// <summary>
        /// The game's lists of recipes that aren't for the crafting grid, each with its name: the anvil's, the barrel's,
        /// clay forming, knapping, the cooking pot's and the alloys (none when the game's recipe system isn't there).
        /// Read by name, so the doctor needs nothing but the game's API to build.
        /// </summary>
        public static List<(string list, List<object> recipes)> StationRecipeLists(ICoreAPI api)
        {
            var lists = new List<(string, List<object>)>();
            object system = null;
            try { system = api?.ModLoader?.GetModSystem("Vintagestory.GameContent.RecipeRegistrySystem"); } catch { }
            if (system == null) return lists;
            foreach (FieldInfo field in system.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                try
                {
                    object value = field.GetValue(system);
                    if (value is string || !(value is IEnumerable many)) continue;
                    var recipes = new List<object>();
                    foreach (object recipe in many) if (recipe != null) recipes.Add(recipe);
                    lists.Add((field.Name, recipes));
                }
                catch { }
            }
            return lists;
        }

        /// <summary>A public property or field of a recipe by its name, looked for from the recipe's own class up (null when it has none).</summary>
        public static object RecipeMember(object from, string name)
        {
            if (from == null) return null;
            const BindingFlags own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (Type type = from.GetType(); type != null; type = type.BaseType)
            {
                try
                {
                    PropertyInfo property = type.GetProperty(name, own);
                    if (property != null && property.GetIndexParameters().Length == 0) return property.GetValue(from);
                    FieldInfo field = type.GetField(name, own);
                    if (field != null) return field.GetValue(from);
                }
                catch { }
            }
            return null;
        }

        /// <summary>Sets a public property or field of a recipe by its name; false when it has none that takes the value.</summary>
        public static bool SetRecipeMember(object recipe, string name, object value)
        {
            if (recipe == null) return false;
            const BindingFlags own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (Type type = recipe.GetType(); type != null; type = type.BaseType)
            {
                try
                {
                    PropertyInfo property = type.GetProperty(name, own);
                    if (property != null && property.CanWrite && property.GetIndexParameters().Length == 0) { property.SetValue(recipe, value); return true; }
                    FieldInfo field = type.GetField(name, own);
                    if (field != null) { field.SetValue(recipe, value); return true; }
                }
                catch { return false; }
            }
            return false;
        }

        /// <summary>Sets a recipe's mark for being on or off; false when the recipe has no such mark.</summary>
        public static bool SetRecipeMark(object recipe, bool on)
        {
            if (recipe == null) return false;
            const BindingFlags own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (Type type = recipe.GetType(); type != null; type = type.BaseType)
            {
                try
                {
                    PropertyInfo property = type.GetProperty("Enabled", own);
                    if (property != null && property.CanWrite && property.PropertyType == typeof(bool)) { property.SetValue(recipe, on); return true; }
                    FieldInfo field = type.GetField("Enabled", own);
                    if (field != null && field.FieldType == typeof(bool)) { field.SetValue(recipe, on); return true; }
                }
                catch { }
            }
            return false;
        }

        /// <summary>
        /// The recipes in those lists that are marked as off, and how many recipes with such a mark were looked at.
        /// A recipe marked as off in its file never reaches a list (the game leaves it out while loading), so one that
        /// is in a list and marked as off was switched off by a mod's code afterwards.
        /// </summary>
        public static List<SwitchedOffRecipe> SwitchedOffRecipes(ICoreAPI api, out int looked)
        {
            looked = 0;
            var found = new List<SwitchedOffRecipe>();
            foreach (var (list, recipes) in StationRecipeLists(api))
            {
                foreach (object recipe in recipes)
                {
                    bool? on = RecipeMember(recipe, "Enabled") as bool?;
                    if (on == null) continue;
                    looked++;
                    if (on == true) continue;
                    AssetLocation name = RecipeMember(recipe, "Name") as AssetLocation;
                    AssetLocation makes = RecipeMember(RecipeMember(recipe, "Output"), "Code") as AssetLocation;
                    string owner = null;
                    foreach (AssetLocation code in new[] { name, makes })
                        if (owner == null && code != null && !string.IsNullOrEmpty(code.Domain) && code.Domain != "game") owner = code.Domain;
                    found.Add(new SwitchedOffRecipe { List = list, Name = name?.ToString(), Makes = makes?.ToString() ?? RecipeMember(recipe, "Code") as string, Owner = owner });
                }
            }
            return found;
        }

        /// <summary>
        /// Recipes a mod marked as off after the game loaded them (1.15.0). The crafting grid goes by that mark; the
        /// anvil, the barrel, clay forming, knapping, the cooking pot and alloying use every recipe in the game's
        /// lists. So a mod's "turn these recipes off" setting that only sets the mark leaves them usable there.
        /// One card for each mod whose recipes they are.
        /// </summary>
        public static void SwitchedOffRecipesCheck(DoctorContext x, bool full)
        {
            if (x.Side != EnumAppSide.Server) return;
            List<SwitchedOffRecipe> off = SwitchedOffRecipes(x.Api, out int looked);
            if (off.Count == 0)
            {
                if (looked > 0 && Listed(x, full)) x.Ok(x.T("recipes-off-ok", looked));
                return;
            }
            foreach (var group in off.GroupBy(r => r.Owner ?? "").OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                ModEntry mod = group.Key.Length == 0 ? null : x.Ev?.Mods?.Get(group.Key);
                int count = group.Count();
                if (group.Key.Length == 0) x.Warn(x.T("recipes-off-title-nomod", count));
                else x.Warn(x.T("recipes-off-title", mod != null ? mod.Name : group.Key, count));
                int shown = 0;
                foreach (SwitchedOffRecipe r in group.OrderBy(r => r.List, StringComparer.Ordinal).ThenBy(r => r.Makes ?? r.Name ?? "", StringComparer.Ordinal))
                {
                    if (shown++ >= 12) continue;
                    string what = r.Makes ?? r.Name ?? "-";
                    if (r.Name != null && r.Name != what) x.Detail(x.T("recipes-off-line-named", StationWords(x, r.List), what, r.Name));
                    else x.Detail(x.T("recipes-off-line", StationWords(x, r.List), what));
                }
                if (count > 12) x.Detail(x.T("recipes-off-more", count - 12));
                if (mod != null) x.About(group.Key);
                x.Explain(x.T("recipes-off-why"));
                x.Advice(x.T("recipes-off-advice"));
            }
        }

        /// <summary>Where a list's recipes are used, in words.</summary>
        static string StationWords(DoctorContext x, string list)
        {
            switch (list)
            {
                case "SmithingRecipes": return x.T("recipes-station-smithing");
                case "BarrelRecipes": return x.T("recipes-station-barrel");
                case "ClayFormingRecipes": return x.T("recipes-station-clay");
                case "KnappingRecipes": return x.T("recipes-station-knapping");
                case "CookingRecipes": return x.T("recipes-station-cooking");
                case "MetalAlloys": return x.T("recipes-station-alloy");
                default: return list;
            }
        }
    }
}
