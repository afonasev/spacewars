using System;

namespace Spacewars.Simulation
{
    public enum AlliedOrderForces { All, MainArmy, FreeGroup }
    public enum AlliedDefenseDuration { Permanent, OneMinute, ThreeMinutes, FiveMinutes }

    public sealed class PlayableAlliedOrder
    {
        public long Id { get; }
        public PlayableOwner Bot { get; }
        public TeamSignalKind Kind { get; }
        public AlliedOrderForces Forces { get; }
        public AlliedDefenseDuration Duration { get; }
        public NavPoint Point { get; }
        public bool Arrived { get; }
        public long? Deadline { get; }

        public PlayableAlliedOrder(long id, PlayableOwner bot, TeamSignalKind kind, AlliedOrderForces forces,
            AlliedDefenseDuration duration, NavPoint point, bool arrived, long? deadline)
        {
            Id = id;
            Bot = bot;
            Kind = kind;
            Forces = forces;
            Duration = duration;
            Point = point;
            Arrived = arrived;
            Deadline = deadline;
        }

        public static int Seconds(AlliedDefenseDuration duration) => duration switch
        {
            AlliedDefenseDuration.OneMinute => 60,
            AlliedDefenseDuration.ThreeMinutes => 180,
            AlliedDefenseDuration.FiveMinutes => 300,
            _ => 0
        };

        internal const int ReinforcingOrder = 1;

        public static PlayableCommand Issue(long generation, string author, TeamSignalKind kind, PlayableOwner? bot,
            NavPoint target) =>
            new PlayableCommand(generation, 0, author,
                kind == TeamSignalKind.Attack ? PlayableCommandKind.AlliedAttack : PlayableCommandKind.AlliedDefend,
                Array.Empty<int>(), target, pad: (int)AlliedDefenseDuration.FiveMinutes,
                siteId: (int)AlliedOrderForces.MainArmy, slotId: ReinforcingOrder,
                targetId: bot.HasValue ? (int)bot.Value + 1 : 0);

        // These commands use existing scalar wire fields. They never carry unit IDs.
        public static PlayableCommand Issue(long generation, string author, TeamSignalKind kind, PlayableOwner? bot,
            AlliedOrderForces forces, AlliedDefenseDuration duration, NavPoint target) =>
            new PlayableCommand(generation, 0, author,
                kind == TeamSignalKind.Attack ? PlayableCommandKind.AlliedAttack : PlayableCommandKind.AlliedDefend,
                Array.Empty<int>(), target, pad: (int)duration, siteId: (int)forces,
                targetId: bot.HasValue ? (int)bot.Value + 1 : 0);

        public static PlayableCommand Edit(long generation, string author, long id, NavPoint? target) =>
            new PlayableCommand(generation, 0, author,
                target.HasValue ? PlayableCommandKind.MoveAlliedOrder : PlayableCommandKind.CancelAlliedOrder,
                Array.Empty<int>(), target ?? default, productionOrderId: id);
    }
}
