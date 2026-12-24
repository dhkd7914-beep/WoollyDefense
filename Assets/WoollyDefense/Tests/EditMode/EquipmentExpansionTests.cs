using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Meta;
using WoollyDefense.Run;
using WoollyDefense.UI;
using WoollyDefense.View;

namespace WoollyDefense.Tests
{
    public class EquipmentExpansionTests
    {
        [SetUp]
        public void Setup()
        {
            DB.Load();
            Outgame.SaveEnabled = false;
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.P.AccountLevel = 10;
        }

        [Test]
        public void AllFamilies_HaveSixGrades_ThreeSkills_AndDistinctSprites()
        {
            var rows = DB.T.Equip;
            var families = rows.GroupBy(x => x.FamilyKey).ToList();
            Assert.AreEqual(16, families.Count);
            Assert.AreEqual(16, families.Select(g => LobbyKit.ItemSprite(g.First().Key)).Distinct().Count());
            foreach (var slot in Outgame.SlotOrder)
                Assert.AreEqual(4, families.Count(g => Outgame.SlotOf(g.First()) == slot));
            foreach (var family in families)
            {
                Assert.AreEqual(6, family.Select(x => x.GradeType).Distinct().Count());
                Assert.AreEqual(1, family.Select(x => x.IconPath).Distinct().Count());
                foreach (var item in family)
                {
                    Assert.AreEqual(item.IconPath, LobbyKit.EquipIconName(item));
                    Assert.AreEqual(item.IconPath, LobbyKit.ItemSprite(item.Key).name);
                    int lv = (int)GradeUtil.Parse(item.GradeType) - (int)EquipGrade.Rare;
                    Assert.AreEqual(lv > 0, !string.IsNullOrEmpty(item.EquipSkill), item.Key);
                    if (lv <= 0) continue;
                    var skill = DB.Skills[item.EquipSkill];
                    Assert.AreEqual(family.Key, skill.Owner);
                    Assert.AreEqual(lv, skill.Level);
                    Assert.IsTrue(skill.EffectKeys.All(DB.SkillEffects.ContainsKey));
                    Assert.IsFalse(string.IsNullOrEmpty(DB.Text(item.DescKey)));
                    Outgame.Equip(Outgame.AddEquip(item.Key));
                    var loadout = SavedLoadout.From(Outgame.BuildLoadout()).ToLoadout();
                    Assert.Contains(item.EquipSkill, loadout.EquipSkills);
                    Assert.AreEqual(1, loadout.EquipSkills.Count(k => DB.Skills[k].Owner == family.Key));
                }
            }
        }

        [Test]
        public void Wishes_RestoreLegacyProfiles_RejectWrongSlot_AndPersist()
        {
            var p = Outgame.P;
            p.EquipWishes = null;
            Outgame.UseProfile(p);
            Assert.IsTrue(Outgame.SlotOrder.All(s => Outgame.EquipWish(s) == null));
            p.EquipWishes = new[] { "F_W04", "F_R03", "missing" };
            Outgame.UseProfile(p);
            Assert.IsNull(Outgame.EquipWish(EquipSlot.Armor));
            Assert.IsNull(Outgame.EquipWish(EquipSlot.Ring));
            Assert.IsFalse(Outgame.SetEquipWish(EquipSlot.Ring, "F_N04"));
            Assert.IsTrue(Outgame.SetEquipWish(EquipSlot.Ring, "F_R03"));
            Assert.IsTrue(Outgame.SetEquipWish(EquipSlot.Ring, "F_R04"));
            Outgame.UseProfile(JsonUtility.FromJson<PlayerProfile>(JsonUtility.ToJson(p)));
            Assert.AreEqual("F_R04", Outgame.EquipWish(EquipSlot.Ring));
            Assert.IsTrue(Outgame.SetEquipWish(EquipSlot.Ring, null));
            Assert.IsNull(Outgame.EquipWish(EquipSlot.Ring));
            Assert.AreEqual("F_W04", Outgame.EquipWish(EquipSlot.Weapon));
        }

        [Test]
        public void Wishes_PreserveSlotAndGradeTotals_AndBothGuarantees()
        {
            void CheckWeights()
            {
                var group = DB.GachaGroups[Outgame.EquipmentGroup];
                var grades = DB.GachaGrades[group.GradeGroupKey];
                Assert.AreEqual(10000, grades.Sum(g => g.GradeRate));
                Assert.AreEqual(10000, grades.Sum(g => g.BonusRate));
                Assert.AreEqual(10000, grades.Sum(g => g.PityRate));
                foreach (var grade in grades)
                {
                    var pool = DB.GachaPool[group.GroupKey + "|" + grade.GachaGrade];
                    Assert.AreEqual(16, pool.Count);
                    foreach (var slot in Outgame.SlotOrder)
                    {
                        var rows = pool.Where(r => Outgame.SlotOf(DB.Equips[r.RewardKey]) == slot).ToList();
                        Assert.AreEqual(2500, rows.Sum(Outgame.DrawWeight));
                        string wish = Outgame.EquipWish(slot);
                        foreach (var row in rows)
                            Assert.AreEqual(wish == null ? 625 : DB.Equips[row.RewardKey].FamilyKey == wish ? 1000 : 500,
                                Outgame.DrawWeight(row));
                    }
                }
            }
            CheckWeights();
            foreach (var slot in Outgame.SlotOrder)
            {
                Assert.IsTrue(Outgame.SetEquipWish(slot, DB.T.Equip.Last(x => Outgame.SlotOf(x) == slot).FamilyKey));
                CheckWeights();
            }
            foreach (var row in DB.T.EquipGacha.Where(x => x.GroupKey == Outgame.RecruitGroup))
                Assert.AreEqual(row.RewardRate, Outgame.DrawWeight(row));
            Outgame.P.Gem = 3000;
            PlayerProfile.Set(Outgame.P.Pity, Outgame.EquipmentGroup, 39);
            var one = Outgame.Pull(DB.GachaProducts.Single(x => x.Key == "Premium_1")).Single();
            Assert.AreEqual("Legendary", one.Grade);
            Assert.AreEqual(0, Outgame.Pity(Outgame.EquipmentGroup));
            var ten = Outgame.Pull(DB.GachaProducts.Single(x => x.Key == "Premium_10"));
            Assert.AreEqual(10, ten.Count);
            Assert.IsTrue(GradeUtil.Parse(ten.Last().Grade) >= EquipGrade.Rare);
        }

        static BattleWorld World(params string[] skills)
        {
            var loadout = RunLoadout.CreateDefault("10001_Captain");
            foreach (var skill in skills) loadout.EquipSkills.Add("PS_EQ_" + skill);
            return new BattleWorld(new RunState(DB.Stages["S_01"], loadout, 17) { Day = 5 });
        }

        static Enemy Wolf(BattleWorld w, int i = 0) =>
            w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, .01f, w.Map.BarricadeDist - 1f - i * .12f);

        [Test]
        public void Hammer_ShopAndWaveEndRepairCarryOneCharge()
        {
            var state = World("W03_2", "N04_2").Run;
            state.BarricadeHp = state.BarricadeMax;
            state.RepairBarricade(5f);
            Assert.IsFalse(state.PendingRepairPulse);
            state.BarricadeHp -= 25f;
            state.RepairBarricade(5f);
            var world = new BattleWorld(RunSave.Capture(new RunController(state)).CreateState());
            Wolf(world);
            world.Step(BattleWorld.FixedDt);
            Assert.IsFalse(world.Run.PendingRepairPulse);
            Assert.AreEqual(1, world.Events.Count(e => e.Kind == FxKind.SkillProc && e.Key == "PS_EQ_W03_2"));
            world.FireWaveEnd();
            Assert.IsTrue(world.Run.PendingRepairPulse);
            var bare = World().Run;
            bare.BarricadeHp -= 25f;
            bare.RepairBarricade(5f);
            Assert.IsFalse(bare.PendingRepairPulse);
        }

        [Test]
        public void EquipmentGrowth_ScalesByLevelBand_AndMatchesLobby()
        {
            var staff = Outgame.AddEquip("EQ_W02_M");
            var row = DB.Equips[staff.Key];
            for (int level = 1; level <= 60; level++)
            {
                staff.Level = level;
                int expected = Mathf.Min(level - 1, 9) * 400 +
                    Mathf.Clamp(level - 10, 0, 20) * 150 + Mathf.Max(level - 30, 0) * 100;
                Assert.AreEqual(expected, DB.EquipLevels["Mythic|" + level].MainBonus);
                for (int i = 0; i < row.MainOptions.Length; i++)
                {
                    float value = Outgame.EquipMainValue(staff, i);
                    Assert.AreEqual(row.MainOptionValues[i] * (1f + expected / 10000f), value, .001f);
                    Assert.AreEqual(value, Outgame.LobbyMainValue(row, level, i), .001f);
                }
            }
        }

        [Test]
        public void LateCampaign_KeepsOpeningAttackCapsAndEarlierStages()
        {
            Assert.AreEqual(66961, DB.StageDay("S_75", 10).HpMag);
            for (int i = 76; i <= 100; i++)
            {
                Assert.LessOrEqual(DB.StageDay($"S_{i}", 1).AtkMag, 48000);
                Assert.LessOrEqual(DB.StageDay($"S_{i}", 2).AtkMag, 62000);
            }
            Assert.AreEqual(47421, DB.StageDay("S_100", 1).AtkMag);
            Assert.AreEqual(135431, DB.StageDay("S_100", 10).HpMag);
            Assert.AreEqual(97984, DB.StageDay("S_100", 10).AtkMag);
        }

        [TestCase(1, 70, 400, 30, 220, 60)]
        [TestCase(2, 110, 600, 40, 330, 90)]
        [TestCase(3, 160, 800, 50, 440, 120)]
        public void Tuning_EquipmentTriggersAndScaling(int lv, int sword, int pulse, int reduce, int push, int echo)
        {
            var w = World("W03_" + lv, "A03_" + lv);
            var hero = w.HeroAttacker();
            SkillEffectRow First(string family) => DB.SkillEffects[DB.Skills["PS_EQ_" + family + "_" + lv].EffectKeys[0]];
            Assert.AreEqual(sword * 100, First("W01").Value);
            Assert.AreEqual(3600, First("W04").Value);
            w.RepairMain(10f, true);
            Assert.IsFalse(w.Run.PendingRepairPulse, "가득 찬 울타리");
            w.Barricades[0].Hp -= 30f;
            w.RepairMain(10f, true);
            w.RepairMain(10f, true);
            w.Step(BattleWorld.FixedDt);
            Assert.IsTrue(w.Run.PendingRepairPulse, "적이 올 때까지 한 번 충전");
            var saved = RunSave.Capture(new RunController(w.Run));
            var restored = JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(saved)).CreateState();
            Assert.IsTrue(restored.PendingRepairPulse);
            var wolf = Wolf(w);
            var boss = w.SpawnEnemy(DB.Units["80001_WolfChief"], 1000f, .01f, w.Map.BarricadeDist - .8f);
            w.Step(BattleWorld.FixedDt);
            w.Step(BattleWorld.FixedDt);
            Assert.IsFalse(w.Run.PendingRepairPulse);
            var waves = w.Events.Where(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_W03_" + lv).ToList();
            Assert.AreEqual(2, waves.Count, "두 적을 각각 한 번 타격");
            Assert.AreEqual(Mathf.Round(hero.Atk * pulse / 100f - wolf.Defence), waves.Single(e => e.EntityId == wolf.Id).Value);
            float before = boss.Hp;
            var shield = w.PlayerSkills.Single(x => x.S.Key == "PS_EQ_A03_" + lv);
            Assert.AreEqual(10f - 2f * lv, shield.S.Cooltime);
            w.Fire(shield, null);
            Assert.AreEqual(before, boss.Hp, "밀리지 않는 보스는 방패 피해도 받지 않음");
            var hit = w.Events.Single(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_A03_" + lv);
            Assert.AreEqual(Mathf.Round(hero.Atk * push / 100f - wolf.Defence), hit.Value);

            var armor = World("A02_" + lv);
            Wolf(armor).Atk = 20f;
            for (int i = 0; i < 550 && !armor.Events.Any(e => e.Kind == FxKind.WallImpact); i++)
                armor.Step(BattleWorld.FixedDt);
            Assert.AreEqual(20f * (1f - reduce / 100f), armor.Events.First(e => e.Kind == FxKind.WallImpact).Value, .01f);

            var state = World("N02_" + lv).Run;
            new RunController(state).DebugSummon("10102_BowLam", 1);
            var flute = new BattleWorld(state);
            var enemy = Wolf(flute);
            var src = flute.MinionAttacker(flute.Minions.Single());
            src.CritChance = 1f;
            flute.DealDamage(enemy, src.Atk, src, false, false);
            Assert.IsFalse(flute.Events.Any(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_N02_" + lv));
            flute.DealDamage(enemy, src.Atk, src, true, false);
            var bonus = flute.Events.Single(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_N02_" + lv);
            Assert.IsFalse(bonus.Crit);
            Assert.AreEqual(Mathf.Round(Mathf.Max(1f, src.Atk * echo / 100f - enemy.Defence)), bonus.Value);
        }

        [Test]
        public void StaffAndFrost_OptionsSurviveLoadout()
        {
            var before = Outgame.BuildLoadout();
            var staff = Outgame.AddEquip("EQ_W02_M");
            Outgame.Equip(staff);
            var after = SavedLoadout.From(Outgame.BuildLoadout()).ToLoadout();
            Assert.AreEqual(2, DB.Equips[staff.Key].MainOptions.Length);
            var a = new RunState(DB.Stages["S_01"], before, 5);
            var b = new RunState(DB.Stages["S_01"], after, 5);
            Assert.Greater(new BattleWorld(b).HeroAttacker().Atk, new BattleWorld(a).HeroAttacker().Atk);
            Assert.Greater(b.Player.R(StatKind.MinionAttack), a.Player.R(StatKind.MinionAttack));
            Assert.AreEqual(29, DB.Equips["EQ_R04_M"].MainOptionValues.Single());
            Assert.AreEqual(180, DB.Equips["EQ_W01_M"].MainOptionValues.Single());
            Assert.AreEqual(120, DB.Equips["EQ_A03_M"].MainOptionValues.Single());
            Assert.AreEqual(228, DB.Equips["EQ_W03_M"].MainOptionValues.Single());
            Assert.AreEqual(84, DB.Equips["EQ_A02_M"].MainOptionValues.Single());
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void Bell_NewMinionAndMergeEachGetOneBuff(int lv)
        {
            var s = World("N01_" + lv).Run;
            var rc = new RunController(s);
            rc.DebugSummon("10102_BowLam", 1);
            Assert.AreEqual(1, s.Board.Slots.Single(m => m != null).PendingBuffs.Count);
            rc.DebugSummon("10102_BowLam", 1);
            rc.DebugSummon("10102_BowLam", 1);
            var result = s.Board.Slots.Single(m => m != null);
            Assert.AreEqual(2, result.Star);
            Assert.AreEqual("BE_EQ_N01_" + lv, result.PendingBuffs.Single().BuffKey);
            var next = new BattleWorld(RunSave.Capture(rc).CreateState());
            Assert.AreEqual(15f, next.Minions.Single().Buffs.Single(x => x.Def.Key == "BE_EQ_N01_" + lv).Remaining);
            Assert.IsEmpty(next.Minions.Single().Data.PendingBuffs);
        }

        [TestCase(1, 3)]
        [TestCase(2, 5)]
        [TestCase(3, 5)]
        public void Crossbow_ThirdAttack_AndCriticalLightning(int lv, int arrows)
        {
            var w = World("W04_" + lv, "R03_" + lv);
            var hit = Wolf(w);
            for (int i = 1; i <= 5; i++) Wolf(w, i);
            var a = w.HeroAttacker();
            a.CritChance = 1f;
            w.DealDamage(hit, lv == 2 ? hit.Hp + 10f : 10f, a, true, false);
            var bolts = w.Projectiles.Where(p => p.Skill?.S.Key == "PS_EQ_R03_" + lv).ToList();
            Assert.AreEqual(lv, bolts.Select(p => p.Target).Distinct().Count());
            Assert.IsFalse(bolts.Any(p => p.Target == hit));
            for (int i = 0; i < 600 && w.Hero.AttackCount < 3; i++)
            {
                w.Step(BattleWorld.FixedDt);
                if (w.Hero.AttackCount < 3)
                    Assert.IsFalse(w.Projectiles.Any(p => p.Skill?.S.Key == "PS_EQ_W04_" + lv));
            }
            Assert.AreEqual(3, w.Hero.AttackCount);
            var volley = w.Projectiles.Where(p => p.Skill?.S.Key == "PS_EQ_W04_" + lv).ToList();
            Assert.AreEqual(arrows, volley.Count);
            Assert.IsTrue(volley.All(p => p.PierceLeft + p.HitIds.Count == (lv == 3 ? 2 : 1)));
            for (int i = 0; i < 50; i++) w.Step(BattleWorld.FixedDt);
            Assert.IsTrue(w.Events.Any(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_R03_" + lv));
            Assert.IsTrue(w.Events.Any(e => e.Kind == FxKind.Damage && e.Key == "PS_EQ_W04_" + lv));
            if (lv == 3) Assert.IsTrue(volley.Any(p => p.HitIds.Count == 2), "관통 화살 2명 적중");
            Assert.AreEqual(lv == 3, w.Events.Any(e => e.Kind == FxKind.Explosion && e.Key == "PJ_Arrow"));
        }

        [TestCase(1, 15, 1)]
        [TestCase(2, 12, 1)]
        [TestCase(3, 12, 2)]
        public void Guard_ChargesOnKill_Persists_AndBlocksOnlyChargedHits(int lv, int kills, int charges)
        {
            var w = World("A04_" + lv);
            for (int n = 1; n <= kills; n++)
            {
                var target = Wolf(w);
                w.DealDamage(target, target.Hp + 10, w.HeroAttacker(), false, true);
                Assert.AreEqual(n < kills ? 0 : charges, w.Run.FenceGuards);
            }
            var saved = RunSave.Capture(new RunController(w.Run));
            var restored = JsonUtility.FromJson<RunSave>(JsonUtility.ToJson(saved)).CreateState();
            Assert.AreEqual(charges, restored.FenceGuards);
            var next = new BattleWorld(restored);
            var fence = next.Barricades[0];
            Wolf(next).Atk = 5f;
            float full = fence.Hp;
            for (int i = 0; i < 900 && fence.Hp >= full; i++) next.Step(BattleWorld.FixedDt);
            Assert.AreEqual(charges, next.Events.Count(e => e.Kind == FxKind.Text && e.Key == "구름 방벽"));
            Assert.AreEqual(0, restored.FenceGuards);
            Assert.Less(fence.Hp, full);
        }

        [TestCase(1, .8f, 9f)]
        [TestCase(2, 1.2f, 8f)]
        [TestCase(3, 1.6f, 7f)]
        public void Frost_FreezesWithinRange_OnlyMythicDealsDamage(int lv, float duration, float cooldown)
        {
            var w = World("R04_" + lv);
            var wolf = Wolf(w);
            for (int i = 0; i < 185; i++) w.Step(BattleWorld.FixedDt);
            var freeze = wolf.Buffs.Single(x => x.SourceKey == "PS_EQ_R04_" + lv);
            Assert.AreEqual(BuffKind.Freeze, freeze.Kind);
            Assert.AreEqual(duration, freeze.Remaining, .11f);
            Assert.AreEqual(cooldown, w.PlayerSkills.Single(x => x.S.Key == freeze.SourceKey).Timer, .11f);
            Assert.AreEqual(lv == 3, w.Events.Any(x => x.Key == freeze.SourceKey && x.Kind == FxKind.Damage));
        }

        [TestCase(1, 2500, .05f)]
        [TestCase(2, 4000, .08f)]
        [TestCase(3, 4000, .08f)]
        public void Necklaces_HasteExpires_RepairAndHealAtWaveEnd(int lv, int haste, float repair)
        {
            var w = World("N03_" + lv, "N04_" + lv);
            var buff = w.PlayerBuffs.Single(x => x.Def.Key == "BE_EQ_N03_" + lv);
            Assert.AreEqual(haste, buff.Def.Value);
            Assert.AreEqual(8f, buff.Remaining);
            Assert.AreEqual(lv == 3, w.PlayerBuffs.Any(x => x.Def.Key == "BE_EQ_SunPower"));
            Wolf(w);
            for (int i = 0; i < 490; i++) w.Step(BattleWorld.FixedDt);
            Assert.IsFalse(w.PlayerBuffs.Any(x => x.SourceKey == buff.SourceKey));
            var fence = w.Barricades[0];
            fence.Hp = fence.Max * .5f;
            w.Run.HeroHp = w.Run.HeroMaxHp * .5f;
            w.FireWaveEnd();
            Assert.AreEqual(.5f + repair, w.Run.BarricadeHp / fence.Max, .001f);
            Assert.AreEqual(lv == 3 ? .55f : .5f, w.Run.HeroHp / w.Run.HeroMaxHp, .001f);
        }

        [UnityTest]
        public IEnumerator Shop_WishSelectionPreviewChangeClear_AndRates()
        {
            EditorSceneManager.OpenScene("Assets/WoollyDefense/Scenes/Main.unity");
            yield return new EnterPlayMode();
            Outgame.SaveEnabled = false;
            float deadline = Time.realtimeSinceStartup + 20f;
            while ((GameRoot.I == null || GameRoot.I.Current == null || GameRoot.I.IsLoading)
                   && Time.realtimeSinceStartup < deadline)
            {
                var title = GameRoot.I != null ? GameRoot.I.UiRoot.Find("Loading/Title") : null;
                if (title != null && title.TryGetComponent<Button>(out var tap) && tap.IsInteractable()) tap.onClick.Invoke();
                yield return null;
            }
            Outgame.UseProfile(Outgame.NewProfile());
            Outgame.P.AccountLevel = 10;
            GameRoot.I.ShowLobby();
            var lobby = (LobbyScreen)GameRoot.I.Current;
            lobby.ShowTab(LobbyScreen.Tab.Shop);
            LobbyPopup.CloseAll();
            lobby.Root.GetComponentsInChildren<Button>().Single(x => x.name == "EquipWishes").onClick.Invoke();
            var p = LobbyPopup.Top;
            void Tap(string name) => p.Body.GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();
            Tap("WishTab_Ring");
            Tap("Wish_F_R03");
            Assert.IsNull(Outgame.EquipWish(EquipSlot.Ring));
            Tap("ApplyWish");
            Assert.AreEqual("F_R03", Outgame.EquipWish(EquipSlot.Ring));
            Tap("Wish_F_R04");
            Tap("ApplyWish");
            Assert.AreEqual("F_R04", Outgame.EquipWish(EquipSlot.Ring));
            p.Close();
            LobbyShopPage.ShowRates(Outgame.EquipmentGroup);
            p = LobbyPopup.Top;
            bool HasRate(decimal rate) => p.Body.GetComponentsInChildren<Text>().Any(x => x.text == rate.ToString("0.######"));
            void Switch(string name) => p.Body.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == name).onClick.Invoke();
            Assert.IsTrue(HasRate(4.425m) && HasRate(2.2125m) && HasRate(2.765625m));
            Switch("10회 마지막");
            Assert.IsTrue(HasRate(8m) && HasRate(4m));
            Switch("40회 보장");
            Assert.IsTrue(HasRate(10m) && HasRate(5m) && HasRate(6.25m));
            p.Close();
            EquipWishPopup.Show();
            p = LobbyPopup.Top;
            Tap("WishTab_Ring");
            Tap("ApplyWish");
            Assert.IsNull(Outgame.EquipWish(EquipSlot.Ring));
            p.Close();
            yield return new ExitPlayMode();
        }
    }
}
