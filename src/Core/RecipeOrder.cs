using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace VintageDoctor
{
    /// <summary>
    /// Crafting-grid recipes that can never be made because the grid finds another one first (1.22.0): one takes "any plank", another oak planks in the same places, and the first is found first.
    /// The grid isn't guessed at: the ingredients of a recipe are laid out as a player would lay them, and the game's own list is gone through in the game's own order with the game's own questions.
    /// Left out is whatever that can't answer for certain: recipes that go in any order, ones that ask for something about the things (what is in a bowl), and ones only a class can make.
    /// </summary>
    public static class RecipeOrder
    {
        public sealed class Hidden
        {
            /// <summary>The recipe nobody ever gets, and what the grid gives instead.</summary>
            public GridRecipe Never, Instead;
        }

        static readonly Dictionary<EnumAppSide, List<Hidden>> known = new Dictionary<EnumAppSide, List<Hidden>>();
        static readonly object gate = new object();
        public static string Error { get; private set; }
        public static void Forget(EnumAppSide side) { lock (gate) known.Remove(side); }

        /// <summary>All of them, worked out once for each side of the game: recipes don't change while it runs. Takes a second or so with many mods, so it is asked for off the main thread first.</summary>
        public static List<Hidden> Of(ICoreAPI api)
        {
            lock (gate)
            {
                if (known.TryGetValue(api.Side, out List<Hidden> list)) return list;
                try { list = Find(api.World.GridRecipes.ToList(), api.World.FastSearchRecipesByIngredient.Select(kv => (kv.Key, (IList<IRecipeBase>)kv.Value)).ToList()); }
                catch (Exception e) { Error = e.GetType().Name + ": " + e.Message; list = new List<Hidden>(); }
                return known[api.Side] = list;
            }
        }

        static bool Plain(GridRecipe r) => r != null && r.Enabled && !r.Shapeless && r.Output?.Code != null && r.ResolvedIngredients != null;

        /// <summary>recipes: which to look at. asked: the game's list of ingredients, in its order, with the recipes each is in.</summary>
        public static List<Hidden> Find(IList<GridRecipe> recipes, IList<(IRecipeIngredientBase key, IList<IRecipeBase> of)> asked)
        {
            var found = new List<Hidden>();
            // Which of the game's ingredients a thing answers to, in the game's order. An exact one is found by its code, only the others have to be asked.
            var exact = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var loose = new List<int>();
            for (int i = 0; i < asked.Count; i++)
            {
                IRecipeIngredientBase key = asked[i].key;
                if (key.MatchingType != EnumRecipeMatchType.Exact || key.Code == null) { loose.Add(i); continue; }
                string code = key.Type + ":" + key.Code;
                if (!exact.TryGetValue(code, out List<int> list)) exact[code] = list = new List<int>();
                list.Add(i);
            }
            var answers = new Dictionary<CollectibleObject, List<int>>(ReferenceEqualityComparer.Instance);
            List<int> Answers(ItemStack stack)
            {
                if (answers.TryGetValue(stack.Collectible, out List<int> list)) return list;
                list = new List<int>();
                if (exact.TryGetValue(stack.Class + ":" + stack.Collectible.Code, out List<int> named)) list.AddRange(named);
                foreach (int i in loose) if (asked[i].key.SatisfiesAsIngredient(stack, false)) list.Add(i);
                list.Sort();
                return answers[stack.Collectible] = list;
            }

            foreach (GridRecipe r in recipes)
            {
                if (!Plain(r) || !string.IsNullOrEmpty(r.RequiresTrait)) continue;
                ItemStack[] laid = LaidOut(r);
                if (laid == null) continue;
                GridRecipe first = null;
                foreach (ItemStack stack in laid)
                {
                    if (stack == null) continue;
                    foreach (int i in Answers(stack))
                    {
                        foreach (IRecipeBase one in asked[i].of)
                            if (one is GridRecipe other && Plain(other) && string.IsNullOrEmpty(other.RequiresTrait) && other.Width == r.Width && other.Height == r.Height && (ReferenceEquals(other, r) || Takes(other, laid))) { first = other; break; }
                        if (first != null) break;
                    }
                    if (first != null) break;
                }
                if (first != null && !ReferenceEquals(first, r) && !first.Output.Code.Equals(r.Output.Code)) found.Add(new Hidden { Never = r, Instead = first });
            }
            return found;
        }

        /// <summary>The things a recipe asks for, each where it goes; null: it leaves something open, or asks for more than the thing itself.</summary>
        static ItemStack[] LaidOut(GridRecipe r)
        {
            var laid = new ItemStack[r.ResolvedIngredients.Length];
            for (int i = 0; i < laid.Length; i++)
            {
                CraftingRecipeIngredient ing = r.ResolvedIngredients[i];
                if (ing == null) continue;
                if (ing.MatchingType != EnumRecipeMatchType.Exact || ing.Attributes != null || ing.ResolvedAttributes != null) return null;
                CollectibleObject what = ing.ResolvedItemStack?.Collectible;
                if (what == null || what.IsMissing) return null;
                laid[i] = new ItemStack(what, Math.Max(1, ing.Quantity));
            }
            return laid;
        }

        static bool Takes(GridRecipe r, ItemStack[] laid)
        {
            if (r.ResolvedIngredients.Length != laid.Length) return false;
            for (int i = 0; i < laid.Length; i++)
            {
                CraftingRecipeIngredient ing = r.ResolvedIngredients[i];
                if (ing == null != (laid[i] == null)) return false;
                if (ing != null && (!ing.SatisfiesAsIngredient(laid[i]) || !laid[i].Collectible.MatchesForCrafting(laid[i], r, ing))) return false;
            }
            return true;
        }
    }
}
