using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Makes a recipe's research prerequisites count as finished for one test and puts the progress back afterwards.
    // Sets the value in ResearchManager's private progress dictionary (no FinishProject: no letters, unlock
    // messages or research mods). RecipeDef.AvailableNow only reads IsFinished of the prerequisites, so no cache needs a reset.
    public static class TestResearch
    {
        private static readonly FieldInfo ProgressField = typeof(ResearchManager).GetField("progress", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void EnsureFinished(TestContext ctx, RecipeDef recipe)
        {
            var progress = ProgressField?.GetValue(Find.ResearchManager) as Dictionary<ResearchProjectDef, float>;
            Assert.NotNull(progress, "ResearchManager.progress not found (API differs)");
            var projects = new List<ResearchProjectDef>();
            if (recipe.researchPrerequisite != null) projects.Add(recipe.researchPrerequisite);
            if (recipe.researchPrerequisites != null) projects.AddRange(recipe.researchPrerequisites);
            foreach (var project in projects)
            {
                if (project.IsFinished) continue;
                float old = project.ProgressReal;
                var captured = project;
                ctx.OnCleanup(() => progress[captured] = old);
                progress[project] = project.Cost;
            }
            Assert.True(recipe.AvailableNow, "precondition: " + recipe.defName + " is still not available after finishing its research");
        }
    }
}
