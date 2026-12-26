using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace VintageDoctor
{
    public static partial class Checks
    {
        /// <summary>A recipe for one character class in a list where the server doesn't check the class.</summary>
        public class ClassRecipe
        {
            /// <summary>The game's list it is in ("SmithingRecipes"...).</summary>
            public string List;
            /// <summary>What it makes, or its name when that can't be read.</summary>
            public string Makes;
            /// <summary>The trait a player needs for it.</summary>
            public string Trait;
        }

        /// <summary>
        /// The recipes outside the crafting grid that are for one character class. (With the world's class recipes
        /// switched off the game takes the class off every recipe while loading, so there are none then.)
        /// </summary>
        public static List<ClassRecipe> ClassRecipesOutsideGrid(ICoreAPI api)
        {
            var found = new List<ClassRecipe>();
            foreach (var (list, recipes) in StationRecipeLists(api))
            {
                foreach (object recipe in recipes)
                {
                    string trait = RecipeMember(recipe, "RequiresTrait") as string;
                    if (string.IsNullOrEmpty(trait)) continue;
                    AssetLocation makes = RecipeMember(RecipeMember(recipe, "Output"), "Code") as AssetLocation;
                    AssetLocation name = RecipeMember(recipe, "Name") as AssetLocation;
                    found.Add(new ClassRecipe { List = list, Makes = makes?.ToString() ?? name?.ToString() ?? "-", Trait = trait });
                }
            }
            return found;
        }

        /// <summary>
        /// World settings the game only half keeps to (1.16.0): each says one thing, and some part of the game doesn't
        /// go by it. Said only while the world is in the state where it shows.
        ///  - Coordinates hidden while the map is allowed: the map's text under the mouse and the list of waypoints
        ///    still give positions. On the check-up too.
        ///  - Recipes for one class outside the crafting grid: only the player's own game checks the class at the
        ///    anvil, clay forming and knapping, and the barrel only when it knows who uses it. On the world page.
        ///  - Fire spread off: lava still sets what is next to it alight. A note, on the check-up too.
        /// </summary>
        public static void HalfKeptSettings(DoctorContext x, bool full)
        {
            if (x.Side != EnumAppSide.Server) return;
            ITreeAttribute config = x.Api?.World?.Config;
            if (config == null) return;
            int said = 0;

            if (!config.GetBool("allowCoordinateHud", true) && config.GetBool("allowMap", true))
            {
                said++;
                x.Info(x.T("halfkept-coords-title"));
                x.Explain(x.T("halfkept-coords-why"));
                x.Advice(x.T("halfkept-coords-advice"));
            }

            if (Listed(x, full))
            {
                List<ClassRecipe> forClasses = ClassRecipesOutsideGrid(x.Api);
                if (forClasses.Count > 0)
                {
                    said++;
                    x.Info(x.T("halfkept-class-title", forClasses.Count));
                    int shown = 0;
                    foreach (ClassRecipe r in forClasses.OrderBy(r => r.List, StringComparer.Ordinal).ThenBy(r => r.Makes, StringComparer.Ordinal))
                    {
                        if (shown++ >= 8) continue;
                        x.Detail(x.T("halfkept-class-line", StationWords(x, r.List), r.Makes, r.Trait));
                    }
                    if (forClasses.Count > 8) x.Detail(x.T("recipes-off-more", forClasses.Count - 8));
                    x.Explain(x.T("halfkept-class-why"));
                    x.Advice(x.T("halfkept-class-advice"));
                }
            }

            // A note on the check-up too (the user asked, 2026-12-27): it is nobody's fault, so it is never more than a note.
            // The game itself reads this one with "off" for a world that doesn't say.
            if (!config.GetBool("allowFireSpread"))
            {
                said++;
                x.Info(x.T("halfkept-fire-title"));
                x.Explain(x.T("halfkept-fire-why"));
            }

            if (said == 0 && Listed(x, full)) x.Ok(x.T("halfkept-ok"));
        }
    }
}
