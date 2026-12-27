using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TheShedding.GameManagement;
using TheShedding.Items;
using UnityEngine;
using UnityEngine.TestTools;

namespace TheShedding.Tests
{
    /// <summary>
    /// GameManager 순수 로직 테스트. 네트워크 어댑터 없이 완전 격리된 환경에서
    /// 메서드 호출 → 상태 변경 → 이벤트 발행을 검증한다.
    ///
    /// GameManager가 네트워크 무지(string playerId만 사용)라서 가능한 테스트 범위.
    /// SerializeField 접근은 Reflection으로 처리 (public API 오염 없이 private 유지).
    /// </summary>
    public class GameManagerTests
    {
        private const int DefaultPlayersPerRobber = 4;
        private const float DefaultRoundDuration = 30f;
        private const int DefaultStolenGoal = 5;

        private GameObject go;
        private GameManager gm;

        [SetUp]
        public void SetUp()
        {
            go = new GameObject("GameManagerTests_GM");
            gm = go.AddComponent<GameManager>();

            // SerializeField initializer가 AddComponent 경로에서 적용되지 않을 수 있어 명시적으로 세팅.
            SetField(gm, "playersPerRobber", DefaultPlayersPerRobber);
            SetField(gm, "roundDurationSeconds", DefaultRoundDuration);
            SetField(gm, "stolenCountGoal", DefaultStolenGoal);
        }

        [TearDown]
        public void TearDown()
        {
            if (go != null) Object.DestroyImmediate(go);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  RequiredRobbers 공식  (ceil(playerCount / playersPerRobber), 최소 1)
        // ═══════════════════════════════════════════════════════════════════

        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(3, 1)]
        [TestCase(4, 1)]
        [TestCase(5, 2)]
        [TestCase(6, 2)]
        [TestCase(7, 2)]
        [TestCase(8, 2)]
        [TestCase(9, 3)]
        public void RequiredRobbers_follows_ceil_formula(int playerCount, int expected)
        {
            for (int i = 1; i <= playerCount; i++) gm.RegisterPlayer($"p{i}");
            Assert.AreEqual(expected, gm.RequiredRobbers);
        }

        [Test]
        public void RequiredRobbers_updates_as_players_leave()
        {
            for (int i = 1; i <= 6; i++) gm.RegisterPlayer($"p{i}"); // 6 → 2
            Assert.AreEqual(2, gm.RequiredRobbers);

            gm.UnregisterPlayer("p6");
            gm.UnregisterPlayer("p5"); // 4명 남음 → 1
            Assert.AreEqual(1, gm.RequiredRobbers);
        }

        [Test]
        public void RequiredRobbers_respects_playersPerRobber_change()
        {
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            SetField(gm, "playersPerRobber", 2);
            // ceil(5/2) = 3
            Assert.AreEqual(3, gm.RequiredRobbers);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  TrySelectRole  — 선점 / 교체 / 캐퍼시티
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void TrySelectRole_succeeds_for_registered_player()
        {
            gm.RegisterPlayer("p1");
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Father));
            Assert.AreEqual(Role.Father, gm.GetRole("p1"));
        }

        [Test]
        public void TrySelectRole_rejects_unregistered_player()
        {
            Assert.IsFalse(gm.TrySelectRole("ghost", Role.Father));
            Assert.AreEqual(Role.Unassigned, gm.GetRole("ghost"));
        }

        [Test]
        public void TrySelectRole_rejects_null_or_empty_playerId()
        {
            Assert.IsFalse(gm.TrySelectRole("", Role.Father));
            Assert.IsFalse(gm.TrySelectRole(null, Role.Father));
        }

        [Test]
        public void TrySelectRole_rejects_Unassigned_role_input()
        {
            gm.RegisterPlayer("p1");
            Assert.IsFalse(gm.TrySelectRole("p1", Role.Unassigned));
        }

        [Test]
        public void TrySelectRole_family_role_rejects_second_claimer()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Father));
            Assert.IsFalse(gm.TrySelectRole("p2", Role.Father));
            Assert.AreEqual(Role.Father, gm.GetRole("p1"));
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p2"));
        }

        [Test]
        public void TrySelectRole_robber_allows_up_to_RequiredRobbers()
        {
            // 5명 → RequiredRobbers = 2
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Robber));
            Assert.IsTrue(gm.TrySelectRole("p2", Role.Robber));
            Assert.IsFalse(gm.TrySelectRole("p3", Role.Robber));
            Assert.AreEqual(2, gm.CountByRole(Role.Robber));
        }

        [Test]
        public void TrySelectRole_switching_role_releases_previous()
        {
            gm.RegisterPlayer("p1");
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Father));
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Mother));

            Assert.AreEqual(Role.Mother, gm.GetRole("p1"));
            Assert.AreEqual(0, gm.CountByRole(Role.Father));
            Assert.AreEqual(1, gm.CountByRole(Role.Mother));
        }

        [Test]
        public void TrySelectRole_reselecting_same_role_is_noop_true()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Father);

            Assert.IsTrue(gm.TrySelectRole("p1", Role.Father));
            Assert.AreEqual(Role.Father, gm.GetRole("p1"));
        }

        [Test]
        public void TrySelectRole_rejects_outside_waiting_state()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            Assert.AreEqual(GameState.InProgress, gm.State);
            Assert.IsFalse(gm.TrySelectRole("p1", Role.Mother));
            Assert.AreEqual(Role.Robber, gm.GetRole("p1"));
        }

        // ═══════════════════════════════════════════════════════════════════
        //  AreAllPlayersReady  — 가드
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void AreAllPlayersReady_false_with_zero_players()
        {
            Assert.IsFalse(gm.AreAllPlayersReady());
        }

        [Test]
        public void AreAllPlayersReady_false_when_someone_unassigned()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            // p2는 역할 없음
            Assert.IsFalse(gm.AreAllPlayersReady());
        }

        [Test]
        public void AreAllPlayersReady_false_when_robber_count_below_required()
        {
            // 5명 → Required = 2
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Mother);
            gm.TrySelectRole("p3", Role.Baby);
            gm.TrySelectRole("p4", Role.Dog);
            gm.TrySelectRole("p5", Role.Robber); // 강도 1명뿐

            Assert.IsFalse(gm.AreAllPlayersReady());
        }

        [Test]
        public void AreAllPlayersReady_true_when_roles_exactly_match()
        {
            // 4명 → Required = 1
            for (int i = 1; i <= 4; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Mother);
            gm.TrySelectRole("p3", Role.Baby);
            gm.TrySelectRole("p4", Role.Robber);

            Assert.IsTrue(gm.AreAllPlayersReady());
        }

        // ═══════════════════════════════════════════════════════════════════
        //  BeginRound  — ready 가드
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void BeginRound_returns_true_when_ready()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            Assert.IsTrue(gm.BeginRound());
            Assert.AreEqual(GameState.InProgress, gm.State);
        }

        [Test]
        public void BeginRound_returns_false_when_not_waiting()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();
            Assert.IsFalse(gm.BeginRound()); // 라운드 중 재호출 거절
        }

        [Test]
        public void BeginRound_returns_false_when_no_players()
        {
            Assert.IsFalse(gm.BeginRound());
            Assert.AreEqual(GameState.Waiting, gm.State);
        }

        [Test]
        public void BeginRound_returns_false_when_role_missing()
        {
            gm.RegisterPlayer("p1"); // 역할 안 쥠
            Assert.IsFalse(gm.BeginRound());
            Assert.AreEqual(GameState.Waiting, gm.State);
        }

        [Test]
        public void BeginRound_returns_false_when_robber_count_mismatch()
        {
            // 5명 → Required=2, 강도 1명만 선택
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Mother);
            gm.TrySelectRole("p3", Role.Baby);
            gm.TrySelectRole("p4", Role.Dog);
            gm.TrySelectRole("p5", Role.Robber);
            Assert.IsFalse(gm.BeginRound());
            Assert.AreEqual(GameState.Waiting, gm.State);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  CheckVictory  — 다중 강도 승패
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Mirror_observes_reason_before_state_event_and_clears_it_in_lobby()
        {
            gm.IsMirror = true;
            var observed = RoundEndReason.None;
            gm.OnStateChanged += _ => observed = gm.EndReason;
            gm.ApplyState(GameState.FamilyWin, RoundEndReason.Timeout);
            Assert.AreEqual(RoundEndReason.Timeout, observed);
            gm.ApplyState(GameState.Waiting, RoundEndReason.None);
            Assert.AreEqual(RoundEndReason.None, observed);
        }

        [Test]
        public void New_round_clears_result_and_allows_previous_casualty_to_spawn()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            Assert.IsTrue(gm.BeginRound());
            gm.ReportPlayerDied("p1");
            Assert.IsFalse(gm.CanSpawnInRound("p1"));
            gm.ResetForNewRound();
            Assert.AreEqual(RoundEndReason.None, gm.EndReason);
            Assert.AreEqual(0, gm.StolenCount);
            Assert.AreEqual(0f, gm.RoundEndTime);
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p1"));
            gm.TrySelectRole("p1", Role.Robber);
            Assert.IsTrue(gm.BeginRound());
            Assert.IsTrue(gm.CanSpawnInRound("p1"));
        }

        [Test]
        public void FamilyWin_when_single_robber_dies()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            gm.ReportPlayerDied("p1");
            Assert.AreEqual(GameState.FamilyWin, gm.State);
            Assert.AreEqual(RoundEndReason.RobbersEliminated, gm.EndReason);
        }

        [Test]
        public void FamilyWin_waits_until_all_robbers_dead()
        {
            // 5명 → Required = 2, Robber 두 명
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Mother);
            gm.TrySelectRole("p3", Role.Baby);
            gm.TrySelectRole("p4", Role.Robber);
            gm.TrySelectRole("p5", Role.Robber);
            gm.BeginRound();

            gm.ReportPlayerDied("p4");
            Assert.AreEqual(GameState.InProgress, gm.State);

            gm.ReportPlayerDied("p5");
            Assert.AreEqual(GameState.FamilyWin, gm.State);
        }

        [Test]
        public void RobberWin_when_single_family_dies()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Robber);
            gm.BeginRound();

            gm.ReportPlayerDied("p1"); // 가족 전원(1명) 사망 → RobberWin
            Assert.AreEqual(GameState.RobberWin, gm.State);
            Assert.AreEqual(RoundEndReason.FamilyEliminated, gm.EndReason);
        }

        [Test]
        public void RobberWin_waits_until_all_family_dead()
        {
            // 4명 → Required=1
            for (int i = 1; i <= 4; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Mother);
            gm.TrySelectRole("p3", Role.Baby);
            gm.TrySelectRole("p4", Role.Robber);
            gm.BeginRound();

            gm.ReportPlayerDied("p1");
            Assert.AreEqual(GameState.InProgress, gm.State);
            gm.ReportPlayerDied("p2");
            Assert.AreEqual(GameState.InProgress, gm.State);
            gm.ReportPlayerDied("p3"); // 가족 3/3 사망 → RobberWin
            Assert.AreEqual(GameState.RobberWin, gm.State);
        }

        [Test]
        public void ReportPlayerDied_ignored_for_unassigned_player()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Robber);
            gm.BeginRound();

            // 등록·역할 둘 다 없는 playerId → GetRole이 Unassigned 반환 → 조용히 무시
            gm.ReportPlayerDied("ghost");
            Assert.AreEqual(GameState.InProgress, gm.State);
        }

        [Test]
        public void RobberWin_when_StolenCount_reaches_goal()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 2);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            gm.ReportItemCountChanged("p1", 100, +1);
            Assert.AreEqual(GameState.InProgress, gm.State);
            Assert.AreEqual(1, gm.StolenCount);

            gm.ReportItemCountChanged("p1", 100, +1);
            Assert.AreEqual(GameState.RobberWin, gm.State);
            Assert.AreEqual(2, gm.StolenCount);
            Assert.AreEqual(RoundEndReason.TheftGoal, gm.EndReason);
        }

        [Test]
        public void ReportItemCountChanged_ignores_non_robber()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);

            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p2", Role.Robber);
            gm.BeginRound();

            gm.ReportItemCountChanged("p1", 100, +1); // Father가 보고 → 무시
            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void ReportItemCountChanged_ignores_item_without_countsAsStolen()
        {
            var db = MakeDatabase((100, false)); // countsAsStolen=false
            SetField(gm, "itemDatabase", db);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            gm.ReportItemCountChanged("p1", 100, +1);
            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void ReportItemCountChanged_negative_delta_decreases_StolenCount()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            gm.ReportItemCountChanged("p1", 100, +3);
            gm.ReportItemCountChanged("p1", 100, -1);
            Assert.AreEqual(2, gm.StolenCount);
        }

        [Test]
        public void ReportItemCountChanged_clamps_StolenCount_to_zero()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            LogAssert.Expect(LogType.Warning, new Regex("StolenCount가 음수로 떨어짐"));
            gm.ReportItemCountChanged("p1", 100, -5);
            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void ReportItemCountChanged_warns_when_delta_would_push_below_zero()
        {
            // 음수로 떨어지는 상황은 집계 체인이 꼬인 신호 — 디버깅용 경고가 반드시 발행돼야 한다.
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();
            gm.ReportItemCountChanged("p1", 100, +2); // StolenCount = 2

            // delta=-3이면 next = -1 → 경고 + 0으로 클램프
            LogAssert.Expect(LogType.Warning, new Regex(@"delta -3.*playerId=p1.*itemId=100"));
            gm.ReportItemCountChanged("p1", 100, -3);

            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void ReportItemCountChanged_does_not_warn_when_delta_lands_on_zero_exactly()
        {
            // 음수가 "되지 않는" 경계. 정확히 0으로 떨어지면 경고 없이 지나가야 한다.
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();
            gm.ReportItemCountChanged("p1", 100, +2);

            // delta=-2 → next = 0 → 경고 없음. LogAssert.Expect를 걸지 않았으므로
            // 만약 경고가 뜨면 Unity 테스트러너가 실패 처리.
            gm.ReportItemCountChanged("p1", 100, -2);

            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void Reports_ignored_outside_InProgress()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            // BeginRound 호출 안 함 → State = Waiting

            gm.ReportPlayerDied("p1");
            gm.ReportItemCountChanged("p1", 100, +1);

            Assert.AreEqual(GameState.Waiting, gm.State);
            Assert.AreEqual(0, gm.StolenCount);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  타임아웃 → FamilyWin
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Timeout_triggers_FamilyWin()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            // RoundEndTime을 과거로 당김 (private setter를 Reflection으로)
            SetProperty(gm, "RoundEndTime", Time.time - 1f);
            // Update()는 private — Reflection으로 호출
            InvokePrivate(gm, "Update");

            Assert.AreEqual(GameState.FamilyWin, gm.State);
            Assert.AreEqual(RoundEndReason.Timeout, gm.EndReason);
        }

        [Test]
        public void Timeout_does_nothing_outside_InProgress()
        {
            SetProperty(gm, "RoundEndTime", Time.time - 1f);
            InvokePrivate(gm, "Update");
            Assert.AreEqual(GameState.Waiting, gm.State);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  이벤트 발행 순서 / 시그니처
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void OnStateChanged_fires_once_per_actual_transition()
        {
            var events = new List<GameState>();
            gm.OnStateChanged += s => events.Add(s);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();     // Waiting → InProgress
            gm.ReportPlayerDied("p1"); // InProgress → FamilyWin

            CollectionAssert.AreEqual(
                new[] { GameState.InProgress, GameState.FamilyWin },
                events);
        }

        [Test]
        public void OnStateChanged_not_fired_for_same_value()
        {
            int count = 0;
            gm.OnStateChanged += _ => count++;

            gm.ResetForNewRound(); // 이미 Waiting에서 Waiting → no fire
            Assert.AreEqual(0, count);
        }

        [Test]
        public void OnRoleAssigned_fires_on_select()
        {
            var assigned = new List<(string pid, Role role)>();
            gm.OnRoleAssigned += (pid, r) => assigned.Add((pid, r));

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Father);

            Assert.AreEqual(1, assigned.Count);
            Assert.AreEqual(("p1", Role.Father), assigned[0]);
        }

        [Test]
        public void OnRoleUnassigned_then_Assigned_on_role_switch()
        {
            var log = new List<string>();
            gm.OnRoleAssigned   += (pid, r) => log.Add($"A:{pid}:{r}");
            gm.OnRoleUnassigned += (pid, r) => log.Add($"U:{pid}:{r}");

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Father);
            gm.TrySelectRole("p1", Role.Mother);

            // 순서: Assigned(Father) → Unassigned(Father) → Assigned(Mother)
            CollectionAssert.AreEqual(
                new[] { "A:p1:Father", "U:p1:Father", "A:p1:Mother" },
                log);
        }

        [Test]
        public void OnRoleUnassigned_fires_on_Unregister()
        {
            var unassigned = new List<(string pid, Role role)>();
            gm.OnRoleUnassigned += (pid, r) => unassigned.Add((pid, r));

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.UnregisterPlayer("p1");

            Assert.AreEqual(1, unassigned.Count);
            Assert.AreEqual(("p1", Role.Robber), unassigned[0]);
        }

        [Test]
        public void OnStolenCountChanged_fires_only_on_actual_change()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            var changes = new List<int>();
            gm.OnStolenCountChanged += c => changes.Add(c);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();
            gm.ReportItemCountChanged("p1", 100, +1); // 0 → 1
            gm.ReportItemCountChanged("p1", 100, +1); // 1 → 2
            gm.ReportItemCountChanged("p1", 100, -1); // 2 → 1

            CollectionAssert.AreEqual(new[] { 1, 2, 1 }, changes);
        }

        [Test]
        public void OnRoundEndTimeChanged_fires_on_BeginRound()
        {
            float? captured = null;
            gm.OnRoundEndTimeChanged += t => captured = t;

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            Assert.IsTrue(captured.HasValue);
            Assert.AreEqual(Time.time + DefaultRoundDuration, captured.Value, 0.1f);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  라운드 리셋 / 플레이어 등록 해제
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void ResetForNewRound_releases_all_roles_and_sets_Waiting()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            var unassigned = new List<(string, Role)>();
            gm.OnRoleUnassigned += (pid, r) => unassigned.Add((pid, r));

            gm.ResetForNewRound();

            Assert.AreEqual(GameState.Waiting, gm.State);
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p1"));
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p2"));
            Assert.AreEqual(2, unassigned.Count);
        }

        [Test]
        public void UnregisterPlayer_releases_role_and_updates_RequiredRobbers()
        {
            for (int i = 1; i <= 5; i++) gm.RegisterPlayer($"p{i}");
            gm.TrySelectRole("p1", Role.Robber);
            Assert.AreEqual(2, gm.RequiredRobbers);

            gm.UnregisterPlayer("p1");

            Assert.AreEqual(Role.Unassigned, gm.GetRole("p1"));
            Assert.AreEqual(0, gm.CountByRole(Role.Robber));
            // 4명 남음 → Required = 1
            Assert.AreEqual(1, gm.RequiredRobbers);
        }

        [Test]
        public void BeginRound_clears_previous_round_state()
        {
            var db = MakeDatabase((100, true));
            SetField(gm, "itemDatabase", db);
            SetField(gm, "stolenCountGoal", 10);

            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();
            gm.ReportItemCountChanged("p1", 100, +3);
            Assert.AreEqual(3, gm.StolenCount);

            gm.ResetForNewRound();
            gm.RegisterPlayer("p1"); // 재등록
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            // 새 라운드 시작 시 StolenCount 리셋 (OnStolenCountChanged 3→0 발행)
            Assert.AreEqual(0, gm.StolenCount);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  접속 끊김 / 재접속 유예
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void MarkDisconnected_during_InProgress_fires_event_with_deadline()
        {
            SetField(gm, "reconnectGraceSeconds", 60f);
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            (string pid, float deadline)? captured = null;
            gm.OnPlayerDisconnected += (pid, dl) => captured = (pid, dl);

            gm.MarkDisconnected("p1");

            Assert.IsTrue(captured.HasValue);
            Assert.AreEqual("p1", captured.Value.pid);
            Assert.AreEqual(Time.time + 60f, captured.Value.deadline, 0.1f);
            Assert.AreEqual(GameState.InProgress, gm.State);
        }

        [Test]
        public void MarkDisconnected_outside_InProgress_fully_unregisters()
        {
            gm.RegisterPlayer("p1");
            // Waiting에서 끊김 → 즉시 완전 이탈
            gm.MarkDisconnected("p1");

            Assert.IsFalse(gm.RegisteredPlayerIds.Contains("p1"));
            Assert.IsFalse(HasDisconnectDeadline(gm, "p1"));
        }

        [Test]
        public void MarkDisconnected_ignored_for_unregistered_player()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            int disconnectEvents = 0;
            gm.OnPlayerDisconnected += (_, _) => disconnectEvents++;

            gm.MarkDisconnected("ghost");

            Assert.AreEqual(0, disconnectEvents);
            Assert.IsFalse(HasDisconnectDeadline(gm, "ghost"));
        }

        [Test]
        public void MarkDisconnected_duplicate_call_is_noop_after_first()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            int disconnectEvents = 0;
            gm.OnPlayerDisconnected += (_, _) => disconnectEvents++;

            gm.MarkDisconnected("p1");
            gm.MarkDisconnected("p1"); // 중복

            Assert.AreEqual(1, disconnectEvents);
        }

        [Test]
        public void MarkDisconnected_already_dead_player_is_noop()
        {
            SetField(gm, "playersPerRobber", 2); // 3명 → Required=2
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.RegisterPlayer("p3");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Robber);
            gm.TrySelectRole("p3", Role.Father);
            gm.BeginRound();
            Assert.AreEqual(GameState.InProgress, gm.State);

            gm.ReportPlayerDied("p1"); // 강도 1명 사망, 1명(p2) 생존

            int disconnectEvents = 0;
            gm.OnPlayerDisconnected += (_, _) => disconnectEvents++;

            gm.MarkDisconnected("p1"); // 이미 사망한 플레이어

            Assert.AreEqual(0, disconnectEvents);
            Assert.IsFalse(HasDisconnectDeadline(gm, "p1"));
        }

        [Test]
        public void MarkReconnected_within_grace_cancels_timer_and_fires_event()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            gm.MarkDisconnected("p1");
            Assert.IsTrue(HasDisconnectDeadline(gm, "p1"));

            string reconnectedPid = null;
            gm.OnPlayerReconnected += pid => reconnectedPid = pid;

            gm.MarkReconnected("p1");

            Assert.AreEqual("p1", reconnectedPid);
            Assert.IsFalse(HasDisconnectDeadline(gm, "p1"));
            Assert.AreEqual(GameState.InProgress, gm.State);
        }

        [Test]
        public void MarkReconnected_without_disconnect_is_noop()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            int reconnectEvents = 0;
            gm.OnPlayerReconnected += _ => reconnectEvents++;

            gm.MarkReconnected("p1");

            Assert.AreEqual(0, reconnectEvents);
        }

        [Test]
        public void DisconnectTimeout_marks_player_dead_and_triggers_FamilyWin()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            gm.MarkDisconnected("p1");
            ForceDisconnectDeadline(gm, "p1", Time.time - 1f); // 과거로 당김

            string expiredPid = null;
            gm.OnPlayerDisconnectExpired += pid => expiredPid = pid;

            InvokePrivate(gm, "Update");

            Assert.AreEqual("p1", expiredPid);
            Assert.AreEqual(GameState.FamilyWin, gm.State);
            Assert.IsFalse(HasDisconnectDeadline(gm, "p1"));
            Assert.AreEqual(RoundEndReason.RobbersEliminated, gm.EndReason);
        }

        [Test]
        public void DisconnectTimeout_two_robbers_one_dead_one_timed_out_triggers_FamilyWin()
        {
            // 리뷰어 원래 시나리오: 강도 2명 중 r1 사망, r2 이탈 후 유예 만료 → FamilyWin
            SetField(gm, "playersPerRobber", 2); // 3명 → Required=2
            gm.RegisterPlayer("r1");
            gm.RegisterPlayer("r2");
            gm.RegisterPlayer("f1");
            gm.TrySelectRole("r1", Role.Robber);
            gm.TrySelectRole("r2", Role.Robber);
            gm.TrySelectRole("f1", Role.Father);
            gm.BeginRound();

            gm.ReportPlayerDied("r1");
            Assert.AreEqual(GameState.InProgress, gm.State);

            gm.MarkDisconnected("r2");
            ForceDisconnectDeadline(gm, "r2", Time.time - 1f);
            InvokePrivate(gm, "Update");

            Assert.AreEqual(GameState.FamilyWin, gm.State);
        }

        [Test]
        public void DisconnectTimeout_last_family_leaves_triggers_RobberWin()
        {
            // 리뷰어 지적 두 번째: 살아있는 마지막 가족이 이탈 → RobberWin이어야 하는데 타임아웃까지 진행되던 버그
            gm.RegisterPlayer("r1");
            gm.RegisterPlayer("f1");
            gm.RegisterPlayer("f2");
            gm.TrySelectRole("r1", Role.Robber);
            gm.TrySelectRole("f1", Role.Father);
            gm.TrySelectRole("f2", Role.Mother);
            gm.BeginRound();

            gm.ReportPlayerDied("f1");
            Assert.AreEqual(GameState.InProgress, gm.State);

            gm.MarkDisconnected("f2");
            ForceDisconnectDeadline(gm, "f2", Time.time - 1f);
            InvokePrivate(gm, "Update");

            Assert.AreEqual(GameState.RobberWin, gm.State);
        }

        [Test]
        public void DisconnectTimeout_OnPlayerDisconnectExpired_fires_before_StateChanged()
        {
            gm.RegisterPlayer("p1");
            gm.TrySelectRole("p1", Role.Robber);
            gm.BeginRound();

            var log = new List<string>();
            gm.OnPlayerDisconnectExpired += pid => log.Add($"expired:{pid}");
            gm.OnStateChanged += s => log.Add($"state:{s}");

            gm.MarkDisconnected("p1");
            ForceDisconnectDeadline(gm, "p1", Time.time - 1f);
            InvokePrivate(gm, "Update");

            CollectionAssert.AreEqual(
                new[] { "expired:p1", "state:FamilyWin" },
                log);
        }

        [Test]
        public void DisconnectTimeout_ignored_outside_InProgress()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();

            gm.MarkDisconnected("p1");
            ForceDisconnectDeadline(gm, "p1", Time.time - 1f);
            gm.ResetForNewRound(); // Waiting으로 복귀 (유예 집합도 비워짐)

            int expiredEvents = 0;
            gm.OnPlayerDisconnectExpired += _ => expiredEvents++;

            InvokePrivate(gm, "Update");

            Assert.AreEqual(0, expiredEvents);
            Assert.AreEqual(GameState.Waiting, gm.State);
        }

        [Test]
        public void ResetForNewRound_clears_disconnect_deadlines()
        {
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            gm.TrySelectRole("p1", Role.Robber);
            gm.TrySelectRole("p2", Role.Father);
            gm.BeginRound();
            gm.MarkDisconnected("p1");
            Assert.IsTrue(HasDisconnectDeadline(gm, "p1"));

            gm.ResetForNewRound();

            Assert.IsFalse(HasDisconnectDeadline(gm, "p1"));
        }

        [Test]
        public void UnregisterPlayer_during_InProgress_cleans_dead_sets_and_rechecks_victory()
        {
            // 방어선 테스트: 어댑터가 실수로 라운드 중 UnregisterPlayer를 불러도 승패 산정이 틀어지지 않아야 한다.
            SetField(gm, "playersPerRobber", 2);
            gm.RegisterPlayer("r1");
            gm.RegisterPlayer("r2");
            gm.RegisterPlayer("f1");
            gm.TrySelectRole("r1", Role.Robber);
            gm.TrySelectRole("r2", Role.Robber);
            gm.TrySelectRole("f1", Role.Father);
            gm.BeginRound();

            gm.ReportPlayerDied("r1"); // deadRobbers = {r1}, robberCount=2
            Assert.AreEqual(GameState.InProgress, gm.State);

            // 리뷰어 시나리오: 이미 죽은 r1이 완전 이탈 → dead 집합에서도 빠져야 함.
            gm.UnregisterPlayer("r1");

            // r2 살아있고 r1은 빠졌으므로 FamilyWin 자동 선언되면 안 된다.
            Assert.AreEqual(GameState.InProgress, gm.State);
            Assert.AreEqual(1, gm.CountByRole(Role.Robber));
        }

        [Test]
        public void UnregisterPlayer_during_InProgress_triggers_victory_when_last_opponent_leaves()
        {
            // 살아있는 마지막 강도/가족이 UnregisterPlayer로 빠지면 즉시 승패 재평가되어야 한다.
            gm.RegisterPlayer("r1");
            gm.RegisterPlayer("f1");
            gm.RegisterPlayer("f2");
            gm.TrySelectRole("r1", Role.Robber);
            gm.TrySelectRole("f1", Role.Father);
            gm.TrySelectRole("f2", Role.Mother);
            gm.BeginRound();

            gm.ReportPlayerDied("f1");

            gm.UnregisterPlayer("f2"); // 살아있는 마지막 가족 이탈

            Assert.AreEqual(GameState.RobberWin, gm.State);
        }

        // ═══════════════════════════════════════════════════════════════════
        //  Network mirror mode (IsMirror + Apply* API)
        // ═══════════════════════════════════════════════════════════════════

        [Test]
        public void Apply_methods_reflect_state_and_fire_events_in_mirror_mode()
        {
            gm.IsMirror = true;

            GameState? seenState = null;
            float? seenEnd = null;
            int? seenCount = null;
            var roleEvents = new List<(string pid, Role role)>();
            var unassignEvents = new List<(string pid, Role prev)>();
            gm.OnStateChanged         += s => seenState = s;
            gm.OnRoundEndTimeChanged  += t => seenEnd = t;
            gm.OnStolenCountChanged   += c => seenCount = c;
            gm.OnRoleAssigned         += (pid, r) => roleEvents.Add((pid, r));
            gm.OnRoleUnassigned       += (pid, prev) => unassignEvents.Add((pid, prev));

            gm.ApplyState(GameState.InProgress);
            gm.ApplyRoundEndTime(123.5f);
            gm.ApplyStolenCount(3);
            gm.ApplyRoleAssigned("p1", Role.Mother);
            gm.ApplyRoleUnassigned("p1", Role.Mother);

            Assert.AreEqual(GameState.InProgress, gm.State);
            Assert.AreEqual(GameState.InProgress, seenState);
            Assert.AreEqual(123.5f, gm.RoundEndTime);
            Assert.AreEqual(123.5f, seenEnd);
            Assert.AreEqual(3, gm.StolenCount);
            Assert.AreEqual(3, seenCount);
            Assert.AreEqual(1, roleEvents.Count);
            Assert.AreEqual(("p1", Role.Mother), roleEvents[0]);
            Assert.AreEqual(1, unassignEvents.Count);
            Assert.AreEqual(("p1", Role.Mother), unassignEvents[0]);
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p1"));
        }

        [Test]
        public void ApplyRoleAssigned_duplicate_call_in_mirror_mode_fires_event_only_once()
        {
            gm.IsMirror = true;

            int assignedCount = 0;
            gm.OnRoleAssigned += (pid, r) => assignedCount++;

            gm.ApplyRoleAssigned("p1", Role.Mother);
            gm.ApplyRoleAssigned("p1", Role.Mother); // 같은 값 재Apply → 노옵
            gm.ApplyRoleAssigned("p1", Role.Mother); // 또 재Apply → 노옵

            Assert.AreEqual(1, assignedCount,
                "같은 역할 재Apply는 이벤트를 발행하지 않아야 한다 (Set*와 일관)");
            Assert.AreEqual(Role.Mother, gm.GetRole("p1"));

            // 교체 케이스는 영향 없음 — Unassigned가 먼저 들어오면 다음 Assigned는 다시 발행된다.
            gm.ApplyRoleUnassigned("p1", Role.Mother);
            gm.ApplyRoleAssigned("p1", Role.Mother);
            Assert.AreEqual(2, assignedCount);
        }

        [Test]
        public void ApplyPlayerRegistered_in_mirror_mode_reflects_count_and_derived_values()
        {
            gm.IsMirror = true;

            // 초기 상태: 명단 비어있음. RequiredRobbers는 최소 1, Ready는 false.
            Assert.AreEqual(0, gm.RegisteredPlayerIds.Count);
            Assert.AreEqual(1, gm.RequiredRobbers);
            Assert.IsFalse(gm.AreAllPlayersReady());

            // 5명 등록 → RequiredRobbers=2 (ceil(5/4)).
            for (int i = 1; i <= 5; i++) gm.ApplyPlayerRegistered($"p{i}");
            Assert.AreEqual(5, gm.RegisteredPlayerIds.Count);
            Assert.AreEqual(2, gm.RequiredRobbers);
            Assert.IsFalse(gm.AreAllPlayersReady(),
                "역할 미할당 상태에서는 Ready가 아니어야 한다");

            // 역할도 미러에 복제 → Ready 조건 충족.
            gm.ApplyRoleAssigned("p1", Role.Robber);
            gm.ApplyRoleAssigned("p2", Role.Robber);
            gm.ApplyRoleAssigned("p3", Role.Mother);
            gm.ApplyRoleAssigned("p4", Role.Baby);
            gm.ApplyRoleAssigned("p5", Role.Dog);
            Assert.IsTrue(gm.AreAllPlayersReady());

            // 1명 이탈 → 명단 4명, RequiredRobbers=1로 재계산.
            gm.ApplyPlayerUnregistered("p5");
            Assert.AreEqual(4, gm.RegisteredPlayerIds.Count);
            Assert.AreEqual(1, gm.RequiredRobbers);
        }

        [Test]
        public void Apply_methods_are_noop_in_local_mode()
        {
            // IsMirror=false(기본값) — 미러가 아닌 권위 모드.
            bool anyEventFired = false;
            gm.OnStateChanged        += _ => anyEventFired = true;
            gm.OnRoundEndTimeChanged += _ => anyEventFired = true;
            gm.OnStolenCountChanged  += _ => anyEventFired = true;
            gm.OnRoleAssigned        += (pid, role) => anyEventFired = true;
            gm.OnRoleUnassigned      += (pid, prev) => anyEventFired = true;

            gm.ApplyState(GameState.InProgress);
            gm.ApplyRoundEndTime(99f);
            gm.ApplyStolenCount(5);
            gm.ApplyRoleAssigned("p1", Role.Robber);
            gm.ApplyRoleUnassigned("p1", Role.Robber);
            gm.ApplyPlayerRegistered("p1");
            gm.ApplyPlayerUnregistered("p1");

            Assert.AreEqual(GameState.Waiting, gm.State);
            Assert.AreEqual(0f, gm.RoundEndTime);
            Assert.AreEqual(0, gm.StolenCount);
            Assert.AreEqual(Role.Unassigned, gm.GetRole("p1"));
            Assert.AreEqual(0, gm.RegisteredPlayerIds.Count,
                "로컬 모드에서 ApplyPlayerRegistered는 명단에 추가되지 않아야 한다");
            Assert.IsFalse(anyEventFired,
                "로컬 모드에서 Apply는 상태를 바꾸지도 이벤트를 발행하지도 않아야 한다");
        }

        [Test]
        public void Mutating_api_is_rejected_in_mirror_mode()
        {
            // Arrange: 권위 모드에서 참조 상태를 만든다.
            gm.RegisterPlayer("p1");
            gm.RegisterPlayer("p2");
            Assert.IsTrue(gm.TrySelectRole("p1", Role.Robber));
            Assert.IsTrue(gm.TrySelectRole("p2", Role.Mother));
            int initialRegistered = gm.RegisteredPlayerIds.Count;

            // 미러 전환 — 이 시점부터 모든 변경 API가 거부돼야 한다.
            gm.IsMirror = true;

            var warn = new Regex(@"\[GameManager\] 미러 모드에서 .+이 호출됐습니다");

            LogAssert.Expect(LogType.Warning, warn);
            gm.RegisterPlayer("p3");

            LogAssert.Expect(LogType.Warning, warn);
            gm.UnregisterPlayer("p1");

            LogAssert.Expect(LogType.Warning, warn);
            gm.MarkDisconnected("p1");

            LogAssert.Expect(LogType.Warning, warn);
            gm.MarkReconnected("p1");

            LogAssert.Expect(LogType.Warning, warn);
            Assert.IsFalse(gm.TrySelectRole("p1", Role.Baby),
                "미러 모드에서 TrySelectRole은 false를 반환해야 한다");

            LogAssert.Expect(LogType.Warning, warn);
            Assert.IsFalse(gm.BeginRound(),
                "미러 모드에서 BeginRound는 false를 반환해야 한다");

            LogAssert.Expect(LogType.Warning, warn);
            gm.ResetForNewRound();

            LogAssert.Expect(LogType.Warning, warn);
            gm.ReportPlayerDied("p1");

            LogAssert.Expect(LogType.Warning, warn);
            gm.ReportItemCountChanged("p1", 1, 1);

            // 상태가 전혀 바뀌지 않았음.
            Assert.AreEqual(initialRegistered, gm.RegisteredPlayerIds.Count);
            Assert.AreEqual(Role.Robber, gm.GetRole("p1"));
            Assert.AreEqual(Role.Mother, gm.GetRole("p2"));
            Assert.AreEqual(GameState.Waiting, gm.State);
            Assert.AreEqual(0, gm.StolenCount);
        }

        [Test]
        public void Update_is_noop_in_mirror_mode()
        {
            // 라운드 진입 + 재접속 유예 큐가 쌓인 상태를 만든다.
            gm.RegisterPlayer("r1");
            gm.RegisterPlayer("f1");
            Assert.IsTrue(gm.TrySelectRole("r1", Role.Robber));
            Assert.IsTrue(gm.TrySelectRole("f1", Role.Mother));
            Assert.IsTrue(gm.BeginRound());
            gm.MarkDisconnected("f1");
            float roundEnd = gm.RoundEndTime;

            // 데드라인을 과거로 당겨두고 미러 모드로 전환 — 권위 모드였다면 Update에서 만료 처리됨.
            ForceDisconnectDeadline(gm, "f1", Time.time - 1f);
            gm.IsMirror = true;

            bool stateChanged = false;
            bool expiredFired = false;
            gm.OnStateChanged              += _ => stateChanged = true;
            gm.OnPlayerDisconnectExpired   += _ => expiredFired = true;

            // Update() private 호출 — 가드가 있다면 아무 이벤트도 발행 안 됨.
            InvokePrivate(gm, "Update");

            Assert.IsFalse(stateChanged, "미러 모드에서는 Update가 상태 전이를 하지 않아야 한다");
            Assert.IsFalse(expiredFired, "미러 모드에서는 재접속 만료 처리가 꺼져야 한다");
            Assert.AreEqual(GameState.InProgress, gm.State);
            Assert.AreEqual(roundEnd, gm.RoundEndTime);
            Assert.IsTrue(HasDisconnectDeadline(gm, "f1"),
                "미러 모드에서는 데드라인 딕셔너리가 비워지지 않아야 한다");
        }

        // ═══════════════════════════════════════════════════════════════════
        //  Helpers
        // ═══════════════════════════════════════════════════════════════════

        private static void SetField<T>(GameManager target, string fieldName, T value)
        {
            var f = typeof(GameManager).GetField(fieldName,
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(f, $"Private field '{fieldName}' not found on GameManager");
            f.SetValue(target, value);
        }

        private static void SetProperty<T>(GameManager target, string propName, T value)
        {
            var p = typeof(GameManager).GetProperty(propName,
                BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(p, $"Property '{propName}' not found on GameManager");
            p.SetValue(target, value); // Reflection은 private setter도 호출 가능
        }

        private static void InvokePrivate(GameManager target, string methodName)
        {
            var m = typeof(GameManager).GetMethod(methodName,
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(m, $"Private method '{methodName}' not found on GameManager");
            m.Invoke(target, null);
        }

        private static Dictionary<string, float> GetDisconnectDeadlines(GameManager target)
        {
            var f = typeof(GameManager).GetField("disconnectDeadlines",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(f, "disconnectDeadlines field not found");
            return (Dictionary<string, float>)f.GetValue(target);
        }

        private static bool HasDisconnectDeadline(GameManager target, string playerId)
            => GetDisconnectDeadlines(target).ContainsKey(playerId);

        /// <summary>EditMode에서 Time.time을 조작할 수 없으니 데드라인 자체를 과거로 당긴다.</summary>
        private static void ForceDisconnectDeadline(GameManager target, string playerId, float deadline)
        {
            var dict = GetDisconnectDeadlines(target);
            Assert.IsTrue(dict.ContainsKey(playerId),
                $"ForceDisconnectDeadline called on '{playerId}' with no active timer");
            dict[playerId] = deadline;
        }

        /// <summary>테스트용 ItemDatabase를 ScriptableObject로 즉석 생성.</summary>
        private static ItemDatabase MakeDatabase(params (int id, bool countsAsStolen)[] entries)
        {
            var db = ScriptableObject.CreateInstance<ItemDatabase>();
            var items = new List<ItemData>();
            foreach (var (id, countsAsStolen) in entries)
            {
                var item = ScriptableObject.CreateInstance<HouseItem>();
                item.id = id;
                item.countsAsStolen = countsAsStolen;
                items.Add(item);
            }

            typeof(ItemDatabase)
                .GetField("items", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(db, items);
            typeof(ItemDatabase)
                .GetMethod("Rebuild", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(db, null);
            return db;
        }
    }
}
