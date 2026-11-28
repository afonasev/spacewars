using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using Spacewars.Runtime;
using Spacewars.Simulation;
using Spacewars.Simulation.Ai;

namespace Spacewars.Tests.EditMode
{
    public sealed class PlayableAiOpeningCompositionTests
    {
        private static bool Until(Func<bool> predicate)=>SpinWait.SpinUntil(predicate,8000);

        [Test] public void NativeDescriptorUsesFiveExecutableOpenings()
        {
            CollectionAssert.AreEqual(new[]{PlayableAiOpening.Safe,PlayableAiOpening.GreedySafe,PlayableAiOpening.BlindRush,PlayableAiOpening.ExplorerAllIn,PlayableAiOpening.Air},PlayableAiOpeningComposition.Supported);
            Assert.AreEqual(PlayableAiOpeningComposition.ProfileBinding(AiProfile.Initial),PlayableAiOpeningComposition.SourceProfileIdentity);
            Assert.AreEqual("native-strategic-ai:opening-v1",PlayableAiOpeningComposition.SourceIdentity);
            Assert.Throws<ArgumentException>(()=>PlayableAiOpeningComposition.Initialize(1,"player-1","foreign@1"));
        }

        [Test] public void StableSeedOwnerAndProfileChooseTheSameOpeningWithoutLiveObservation()
        {
            var left=PlayableAiOpeningComposition.Initialize(41,"player-1");
            var right=PlayableAiOpeningComposition.Initialize(41,"player-1");
            Assert.True(left.SemanticallyEquals(right));
            Assert.AreEqual(PlayableAiOpeningPhase.Active,left.Phase);Assert.AreEqual(1,left.Intent.Explorer);Assert.AreEqual(1,left.Intent.Tank);Assert.AreEqual(.5,left.Intent.ExplorerShare);
            Assert.False(typeof(PlayableAiOpeningCompositionState).GetProperties().Any(x=>x.Name.Contains("Enemy")||x.Name.Contains("Vision")||x.Name.Contains("Geometry")||x.Name.Contains("Action")));
        }

        [Test] public void DeterministicSelectorCanRepresentEveryNativeOpening()
        {
            var selected=new HashSet<PlayableAiOpening>();
            for(var seed=0;seed<10000&&selected.Count<PlayableAiOpeningComposition.Supported.Count;seed++)selected.Add(PlayableAiOpeningComposition.Initialize(seed,"player-1").Opening);
            CollectionAssert.AreEquivalent(PlayableAiOpeningComposition.Supported,selected);
        }

        [TestCase(PlayableAiOpening.Safe, AiOpeningObjective.Relay, AiOpeningObjective.EnemyArmy)]
        [TestCase(PlayableAiOpening.GreedySafe, AiOpeningObjective.Relay, AiOpeningObjective.EnemyMine)]
        [TestCase(PlayableAiOpening.BlindRush, AiOpeningObjective.EnemyArmy, AiOpeningObjective.EnemyMine)]
        [TestCase(PlayableAiOpening.ExplorerAllIn, AiOpeningObjective.EnemyArmy, AiOpeningObjective.ExposedBuilding)]
        [TestCase(PlayableAiOpening.Air, AiOpeningObjective.EnemyMine, AiOpeningObjective.ExposedBuilding)]
        public void EachOpeningDrawsBothOfItsFirstObjectivesAndRetainsTheDraw(
            PlayableAiOpening opening, object first, object second)
        {
            var states = Enumerable.Range(0,32).Select(seed =>
                PlayableAiOpeningComposition.Initialize(seed,"player-1",forcedOpening:opening)).ToArray();
            CollectionAssert.AreEquivalent(new[] {first,second}, states.Select(state => (object)state.FirstObjective).Distinct());
            foreach (var state in states)
                Assert.AreEqual(state.FirstObjective,state.Restore().FirstObjective);
        }

        [Test] public void TunedExpertAndCheaterChooseTheEarlyFactoryAndForcedOpeningsStillWork()
        {
            var data=AiProfile.Initial.CopyData();
            var field=AiProfileMetadata.Field("difficulty.expert.opening.earlyGroundShare");
            Assert.Contains(field,NativeBalanceFields.AiLabFields.ToList());
            NativeBalanceFields.Write(field,data,1);
            var profile=new AiProfile(data);
            for(int seed=0;seed<20;seed++)
            {
                var expert=PlayableAiOpeningComposition.Initialize(seed,"player-1",aiProfile:profile,difficulty:AiDifficulty.Expert);
                var cheater=PlayableAiOpeningComposition.Initialize(seed,"player-1",aiProfile:profile,difficulty:AiDifficulty.Cheater);
                var veteran=PlayableAiOpeningComposition.Initialize(seed,"player-1",aiProfile:profile,difficulty:AiDifficulty.Veteran);
                Assert.AreEqual(PlayableAiOpening.BlindRush,expert.Opening);
                Assert.True(expert.SemanticallyEquals(cheater));
                Assert.True(veteran.SemanticallyEquals(PlayableAiOpeningComposition.Initialize(seed,"player-1",aiProfile:profile)));
                Assert.AreEqual(PlayableAiOpening.Air,PlayableAiOpeningComposition.Initialize(seed,"player-1",aiProfile:profile,forcedOpening:PlayableAiOpening.Air,difficulty:AiDifficulty.Expert).Opening);
            }
        }

        [Test] public void AuthorityCaptureAndRestoreRetainOwnerIntentWithoutRerolling()
        {
            var authority=new PlayableAiOpeningCompositionAuthority();var player=authority.Initialize(57,"player-1");var other=authority.Initialize(57,"player-2");
            Assert.AreNotEqual(player.OwnerId,other.OwnerId);Assert.IsNull(authority.ForOwner("enemy-private"));
            var snapshot=authority.Capture();var restored=new PlayableAiOpeningCompositionAuthority();restored.Restore(snapshot);
            Assert.True(player.SemanticallyEquals(restored.ForOwner("player-1")));Assert.True(other.SemanticallyEquals(restored.ForOwner("player-2")));
            Assert.Throws<ArgumentException>(()=>restored.Restore(new[]{player,player}));
        }

        [Test] public void DiagnosticStartupOwnsIntentButEmitsNoCommand()
        {
            using(var runtime=new PlayableRuntime(PlayableProfile.Default,101,61,false))
            {
                Assert.True(Until(()=>runtime.Latest.Tick>1));var run=new PlayableAiDiagnosticRun(runtime,"native-flat-sandbox-u6","source:opening-composition-u6","opening-composition-u6-fixtures-v1");
                Assert.NotNull(run.OpeningCompositionAuthority);Assert.AreSame(runtime.OpeningCompositionAuthority,run.OpeningCompositionAuthority);Assert.AreSame(runtime.OpeningComposition,run.OpeningComposition);Assert.AreEqual(61,run.OpeningComposition.MatchSeed);Assert.AreEqual("player-1",run.OpeningComposition.OwnerId);Assert.Zero(run.Records.Count);
                runtime.RequestStop();Assert.True(Until(()=>runtime.IsStopped));
            }
        }
    }
}
