using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Maps;
using WoollyDefense.Meta;
using WoollyDefense.Run;

namespace WoollyDefense.Tests
{
    /// <summary>타일맵 전투 맵 — 프리팹에서 길 · 칸을 읽는지, 늑대가 길을 따라 걷고 바리케이드 앞에 줄 서는지.</summary>
    public class MapTests
    {
        [OneTimeSetUp]
        public void Setup()
        {
            DB.Reload();
            Outgame.SaveEnabled = false;
        }

        [Test]
        public void EveryMap_BakesFromTilemapPrefab()
        {
            foreach (var row in DB.T.BattleMap)
            {
                var prefab = Resources.Load<GameObject>(row.BgPrefab);
                Assert.IsNotNull(prefab, $"{row.Key}: 맵 프리팹 없음 ({row.BgPrefab})");
                var info = new BattleMapInfo { Key = row.Key, PrefabPath = row.BgPrefab };
                Assert.IsTrue(MapBaker.Bake(prefab, info, out var err), $"{row.Key}: {err}");
                Assert.IsTrue(DB.Maps[row.Key].FromTilemap, $"{row.Key}: DB 가 타일맵을 쓰지 않음");

                // 길은 한 칸씩 이어진다
                for (int i = 1; i < info.Path.Length; i++)
                    Assert.AreEqual(info.CellSize, Vector2.Distance(info.Path[i - 1], info.Path[i]), 1e-3, $"{row.Key}: {i}번째 길 칸이 떨어져 있음");
                Assert.Greater(info.BarricadeDist, 2f, $"{row.Key}: 바리케이드가 스폰에 너무 가까움");
                Assert.Less(info.BarricadeDist, info.HeroDist - 1f, $"{row.Key}: 바리케이드가 영웅에 너무 가까움");
                Assert.AreEqual(0f, info.Hero.x, 0.01f, $"{row.Key}: 영웅이 화면 가운데가 아님");

                // 스테이지가 쓰는 칸 수만큼 배치 칸이 있고, 영웅에 가까운 칸부터 채운다
                foreach (var st in DB.StageList.Where(s => s.BattleMapKey == row.Key))
                    Assert.GreaterOrEqual(info.Slots.Length, st.SlotCount, $"{st.Key}: 칸 부족");
                Assert.AreEqual(12, info.Slots.Length, row.Key);
                for (int i = 1; i < info.Slots.Length; i++)
                {
                    if (i == row.MaxSlot) continue; // 기본 칸 다음에 이동용 칸이 이어진다.
                    Assert.LessOrEqual((info.Slots[i - 1] - info.Hero).sqrMagnitude, (info.Slots[i] - info.Hero).sqrMagnitude + 1e-4f);
                }
            }
        }

        [Test]
        public void EachRegionHasTwoConnectedSixCellDeploymentGrids()
        {
            foreach (var map in DB.Maps.Values)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    var cells = map.SlotCells.Where((cell, i) => map.Slots[i].x * side > 0f)
                        .ToHashSet();
                    Assert.AreEqual(6, cells.Count, map.Key);
                    var frontier = new System.Collections.Generic.Queue<Vector3Int>();
                    frontier.Enqueue(cells.First());
                    cells.Remove(frontier.Peek());
                    while (frontier.Count > 0)
                    {
                        var cell = frontier.Dequeue();
                        foreach (var step in new[] { Vector3Int.up, Vector3Int.down, Vector3Int.left, Vector3Int.right })
                            if (cells.Remove(cell + step)) frontier.Enqueue(cell + step);
                    }
                    Assert.IsEmpty(cells, map.Key);
                }
            }
        }

        [Test]
        public void AllTwelvePositions_AreFillableMovableAndSaved()
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(), 5);
            var rc = new RunController(s);
            var board = s.Board;
            var merges = new System.Collections.Generic.List<MergeInfo>();
            Assert.AreEqual(12, board.SlotCount);
            for (int i = 0; i < board.SlotCount; i++)
            {
                var minion = board.Create("10201_SwordLam", 5);
                Assert.AreEqual(SummonOutcome.Placed, board.Summon(minion, merges, out int slot));
                Assert.AreEqual(board.Order[i], slot);
            }

            int extra = board.Order.Last();
            var moved = board.Slots[0];
            Assert.IsTrue(rc.TryReposition(0, extra, moved));
            Assert.IsNotNull(board.Slots[0]);
            Assert.AreSame(moved, board.Slots[extra]);
            Assert.AreEqual(SummonOutcome.Overflow, board.Summon(board.Create(moved.UnitKey, 5), merges, out _));

            var restored = RunSave.Capture(rc, RunSaveMode.Ready).CreateState().Board;
            Assert.AreEqual(12, restored.Count);
            Assert.IsNotNull(restored.Slots[0]);
            Assert.AreEqual(moved.Uid, restored.Slots[extra].Uid);
        }

        [Test]
        public void Wolves_WalkOnThePath_AndQueueAtBarricade()
        {
            foreach (var stage in new[] { "S_01", "S_02", "S_03" })
            {
                var s = new RunState(DB.Stages[stage], RunLoadout.CreateDefault(), 5) { Day = 1 };
                s.BarricadeHp = s.BarricadeMax;
                var w = new BattleWorld(s);
                var map = w.Map;
                Assert.IsTrue(map.FromTilemap, stage);
                // 미니언 · 영웅이 못 잡도록 체력을 크게
                var wolves = Enumerable.Range(0, 7).Select(i => w.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 1f, -0.8f - i * 0.4f)).ToList();
                float hp0 = w.Barricades[0].Hp;
                float maxOff = 0f;
                string Dbg() => $"t={w.Time:0.0} bar(d={w.Barricades[0].Dist:0.0}, hp={w.Barricades[0].Hp:0}) | " +
                                string.Join(" ", wolves.Select(e => $"[d={e.Dist:0.0} b={e.BlockIndex}]"));
                void Run(System.Func<bool> until, float seconds)
                {
                    for (int t = 0; t < 60 * seconds && !w.Ended && !until(); t++)
                    {
                        w.Step(BattleWorld.FixedDt);
                        foreach (var e in wolves.Where(e => !e.Dead && e.Dist >= 0f))
                            maxOff = Mathf.Max(maxOff, Vector2.Distance(e.Pos, map.Eval(map.Project(e.Pos))));
                    }
                }

                // 1) 바리케이드 앞에 줄을 서고 맨 앞 줄이 친다
                // 그날 웨이브 늑대가 먼저 칠 수 있으므로 (2026-12-08 등장 시각 0.6배) 시험용 늑대가 줄을 설 때까지 기다린다
                Run(() => wolves.Count(e => !e.Dead && e.InQueue && e.BlockIndex == 0) >= 3, 30f);
                Run(() => w.Barricades[0].Hp < hp0, 5f);
                Assert.Less(w.Barricades[0].Hp, hp0, $"{stage}: 맨 앞 줄이 바리케이드를 치지 않음 {Dbg()}");
                Run(() => false, 1.5f);
                var queued = wolves.Where(e => !e.Dead && e.InQueue && e.BlockIndex == 0).ToList();
                Assert.GreaterOrEqual(queued.Count, 3, $"{stage}: 바리케이드 앞 대열이 없음 {Dbg()}");
                Assert.IsTrue(queued.All(e => e.Dist < w.Barricades[0].Dist), $"{stage}: 바리케이드를 지나친 늑대 {Dbg()}");

                // 2) 바리케이드가 무너지면 다시 길을 따라 영웅 앞까지 가서 줄을 선다
                Run(() => !w.Barricades[0].Alive, 40f);
                Assert.IsFalse(w.Barricades[0].Alive, $"{stage}: 바리케이드가 안 무너짐 {Dbg()}");
                Run(() => w.HeroQueue.Count >= 3, 10f);
                Assert.GreaterOrEqual(w.HeroQueue.Count, 3, $"{stage}: 무너진 뒤 영웅 앞 대열이 없음 {Dbg()}");
                Assert.IsTrue(w.HeroQueue.All(e => e.Dist > w.Barricades[0].Dist && e.Dist < map.HeroDist), $"{stage}: 영웅 앞 대열 위치 {Dbg()}");
                Assert.Less(maxOff, map.CellSize * 0.5f, $"{stage}: 늑대가 길 밖으로 나감");
            }
        }

        [Test]
        public void Harvest_WolvesUseBothEntrancesAndShareTheBarricadeQueue()
        {
            var state = new RunState(DB.Stages["S_04"], RunLoadout.CreateDefault(), 5) { Day = 1 };
            var world = new BattleWorld(state);
            var map = world.Map;
            Assert.IsTrue(map.HasAlternatePath);
            var right = map.Route(true);
            Assert.Less(map.Spawn.x, 0f);
            Assert.Greater(right.Spawn.x, 0f);
            Assert.AreEqual(map.HeroDist, right.HeroDist);
            Assert.AreEqual(map.Barricade, right.Barricade);
            Assert.AreEqual(map.Eval(map.SharedPathStartDist), right.Eval(map.SharedPathStartDist));
            Assert.AreEqual(map.CellSize * 2f, map.BarricadeDist - map.SharedPathStartDist, 1e-3f);

            var arrivals = new System.Collections.Generic.List<Enemy>();
            for (int tick = 0; tick < 60 * 12 && arrivals.Count < 2; tick++)
            {
                world.Step(BattleWorld.FixedDt);
                foreach (var wolf in world.Enemies.Where(e => !e.IsBoss && !arrivals.Contains(e)))
                {
                    wolf.Hp = wolf.MaxHp = 100000f;
                    arrivals.Add(wolf);
                }
            }
            Assert.GreaterOrEqual(arrivals.Count, 2);
            Assert.IsFalse(arrivals[0].AlternateRoute);
            Assert.IsTrue(arrivals[1].AlternateRoute);
            Assert.Less(arrivals[0].Pos.x, 0f);
            Assert.Greater(arrivals[1].Pos.x, 0f);

            for (int tick = 0; tick < 60 * 20 && !arrivals.Take(2).All(e => e.InQueue); tick++)
                world.Step(BattleWorld.FixedDt);
            foreach (var wolf in arrivals.Take(2))
            {
                Assert.AreEqual(0, wolf.BlockIndex);
                Assert.GreaterOrEqual(wolf.Dist, map.SharedPathStartDist);
                Assert.Contains(wolf, world.Barricades[0].Queue);
            }
        }

        [Test]
        public void Amethyst_WolfCrossesPortalInOneStepAndCannotBePushedIntoTheGap()
        {
            var state = new RunState(DB.Stages["S_07"], RunLoadout.CreateDefault(), 5) { Day = 1 };
            var world = new BattleWorld(state);
            var map = world.Map;
            Assert.IsTrue(map.HasPortal);
            Assert.Less(map.PortalExitDist, map.BarricadeDist);
            var wolf = world.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 1f, map.PortalEntryDist - 0.005f);
            wolf.BaseMove = 3f;

            world.Step(BattleWorld.FixedDt);

            Assert.GreaterOrEqual(wolf.Dist, map.PortalExitDist);
            Assert.Less(Vector2.Distance(wolf.Pos, map.Eval(map.PortalExitDist)), 0.4f);
            var portal = world.Events.Where(e => e.Kind == FxKind.Portal && e.EntityId == wolf.Id).ToArray();
            Assert.AreEqual(2, portal.Length);
            Assert.AreEqual(map.Eval(map.PortalEntryDist), portal[0].Pos);
            Assert.AreEqual(map.Eval(map.PortalExitDist), portal[1].Pos);

            world.Knockback(wolf, 4f);
            Assert.AreEqual(map.PortalExitDist, wolf.KnockToDist);
        }

        [TestCase("S_02", 0.75f)]
        [TestCase("S_09", 1.30f)]
        public void SpeedGround_ChangesWalkingAndRushOnlyInsideTheMarkedCells(string stage, float factor)
        {
            var run = new RunState(DB.Stages[stage], RunLoadout.CreateDefault(), 5) { Day = 1 };
            var world = new BattleWorld(run);
            var map = world.Map;
            var wolf = world.SpawnEnemy(DB.Units["70001_Wolf"], 1000f, 0f, 0f);
            wolf.BaseMove = 2f;
            float start = map.SpeedZoneStart, end = map.SpeedZoneEnd;
            Assert.Greater(end, start);
            float dt = BattleWorld.FixedDt;

            float StepFrom(float distance, float rushTo = 0f)
            {
                wolf.Dist = distance;
                wolf.RushTo = rushTo;
                wolf.Pos = world.PosOf(wolf);
                world.Step(dt);
                return wolf.Dist - distance;
            }

            Assert.AreEqual(2f * dt, StepFrom(start - 1f), 0.0001f);
            Assert.AreEqual(2f * factor * dt, StepFrom(start + 1f), 0.0001f);
            Assert.AreEqual(2f * dt, StepFrom(end + 0.2f), 0.0001f);
            Assert.AreEqual((1f + factor) * dt, StepFrom(start - dt), 0.0001f);
            Assert.AreEqual((1f + factor) * dt, StepFrom(end - factor * dt), 0.0001f);

            float rush = DB.RuleInt("EnemyRushSpeed", 80000) / 10000f;
            Assert.AreEqual(rush * factor * dt, StepFrom(start + 1f, end + 1f), 0.0001f);
        }

        [TestCase("S_01", "slow")]
        [TestCase("S_02", "slow")]
        [TestCase("S_03", "portal")]
        [TestCase("S_04", "split")]
        [TestCase("S_05", "slow")]
        [TestCase("S_06", "fast")]
        [TestCase("S_07", "portal")]
        [TestCase("S_08", "portal")]
        [TestCase("S_09", "fast")]
        [TestCase("S_10", "split")]
        public void EachRegionLoadsItsMechanicAndKeepsAllDeploymentCells(string stage, string mechanic)
        {
            var map = DB.Maps[DB.Stages[stage].BattleMapKey];
            Assert.AreEqual(12, map.Slots.Length);
            Assert.AreEqual(mechanic == "portal", map.HasPortal);
            Assert.AreEqual(mechanic == "split", map.HasAlternatePath);
            float expectedRate = mechanic == "fast" ? 1.30f : mechanic == "slow" ? 0.75f : 1f;
            Assert.AreEqual(expectedRate, map.SpeedZoneMultiplier);
            if (map.HasAlternatePath)
            {
                Assert.AreEqual(map.HeroDist, map.Route(true).HeroDist);
                Assert.AreEqual(map.Barricade, map.Route(true).Barricade);
                Assert.Greater(map.BarricadeDist, map.SharedPathStartDist);
            }
        }

        [Test]
        public void TargetPriority_Front_IsFarthestAlongPath()
        {
            var s = new RunState(DB.Stages["S_01"], RunLoadout.CreateDefault(), 3) { Day = 1 };
            var w = new BattleWorld(s);
            var back = w.SpawnEnemy(DB.Units["70001_Wolf"], 10f, 1f, 2f);
            var front = w.SpawnEnemy(DB.Units["70001_Wolf"], 10f, 1f, w.Map.BarricadeDist - 1f);
            Assert.AreEqual(front, w.SelectTarget(w.Hero.Pos, 99f, "Front"));
            Assert.AreEqual(front, w.FrontEnemies(1, w.Hero.Pos, 0f)[0]);
            Assert.AreNotEqual(back, w.SelectTarget(w.Hero.Pos, 99f, "Front"));
        }
    }
}
