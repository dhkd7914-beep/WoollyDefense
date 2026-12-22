using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Data;
using WoollyDefense.View;

namespace WoollyDefense.Tests
{
    public class ForgeFeedbackTests
    {
        HashSet<string> cues;
        Type router;
        [OneTimeSetUp]
        public void Load()
        {
            DB.Load();
            var registry=Resources.Load<ForgeBattleSet>("ForgeBattleSet");
            Assert.IsNotNull(registry);
            cues=new HashSet<string>();
            foreach(var go in registry.combat)
            {
                Assert.IsNotNull(go);
                Assert.IsTrue(cues.Add(go.name.Substring("Recipe_wool_".Length)),go.name);
                Assert.IsNotNull(go.GetComponent("VfxForgePlayer"),go.name);
                var layers=go.GetComponentsInChildren<ParticleSystemRenderer>(true);
                Assert.IsNotEmpty(layers,go.name);
                foreach(var layer in layers)
                {
                    Assert.IsNotNull(layer.sharedMaterial,go.name);
                    Assert.IsNotNull(layer.sharedMaterial.shader,go.name);
                }
            }
            Assert.GreaterOrEqual(cues.Count,54);
            router=typeof(ForgeBattleSet).Assembly.GetType("WoollyDefense.View.ForgeBattleEffects",true);
        }
        string Map(string method,string key) => (string)router.GetMethod(method,
            BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,new object[]{key});

        [Test] public void EveryProjectileHasAnImpactAndEachFlyingProjectileHasArt()
        {
            foreach(var p in DB.Projectiles.Values)
            {
                Assert.IsTrue(cues.Contains(Map("Impact",p.Key)),p.Key);
                if(p.ProjectileMoveType is "Fixed" or "Instant")continue;
                var tex=Resources.Load<Texture2D>("ForgeShots/"+p.Key);
                Assert.IsNotNull(tex,p.Key);
                Assert.GreaterOrEqual(tex.width,256,p.Key);
                Assert.AreEqual(FilterMode.Bilinear,tex.filterMode,p.Key);
            }
        }
        [Test] public void AllChoiceTargetsAndEffectsAreSupported()
        {
            var supported=new[]{"StatMod","SummonMinion","BarricadeRepair","HeroHeal","MinionStarUp","JudgeMod"};
            foreach(var c in DB.Choices.Values)
            {
                Assert.IsTrue(c.TagTarget is "Minion" or "Hero" or "Run" || DB.MinionTypes.Any(t=>t.SkillTag==c.TagTarget),c.Key);
                if(!string.IsNullOrEmpty(c.SkillKey))Assert.IsTrue(DB.Skills.ContainsKey(c.SkillKey),c.Key);
                foreach(var id in c.EffectKeys)CollectionAssert.Contains(supported,DB.RunEffects[id].EffectType,c.Key);
                Assert.IsTrue(cues.Contains(Map("Affinity",c.SkillKey)),c.Key);
            }
        }
        [Test] public void AllSkillsResolveToKnownEffects()
        {
            foreach(var s in DB.Skills.Values)
            {
                if(!string.IsNullOrEmpty(s.ProjectileKey))Assert.IsTrue(DB.Projectiles.ContainsKey(s.ProjectileKey),s.Key);
                foreach(var k in s.EffectKeys)Assert.IsTrue(DB.SkillEffects.ContainsKey(k),s.Key);
                Assert.IsTrue(cues.Contains(Map("Affinity",s.Key)),s.Key);
            }
            foreach(var ab in DB.HeroAbilityByHero.Values)Assert.IsTrue(cues.Contains(Map("Affinity",ab.AbilityType)),ab.Key);
        }
    }
}
