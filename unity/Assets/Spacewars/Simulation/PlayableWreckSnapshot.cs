using System;
namespace Spacewars.Simulation
{
    // Immutable authority projection. No HP/selection state; an explicit hit removes it.
    public sealed class PlayableWreckSnapshot
    {
        public int PhysicalLayer{get;}
        public NavPoint DeathPosition { get; }
        public NavPoint PositionAt(long tick)
        {
            if (tick >= LandTick || DeathPosition.Equals(Position)) return Position;
            double t = (double)Math.Max(0, tick - DeathTick) / (LandTick - DeathTick);
            return new NavPoint(DeathPosition.X + (Position.X - DeathPosition.X) * t,
                DeathPosition.Z + (Position.Z - DeathPosition.Z) * t);
        }
        public int Id{get;} public PlayableOwner Owner{get;} public PlayableEntityKind Kind{get;}
        public NavPoint Position{get;} public double Heading{get;} public double Radius{get;}
        public double DeathHeight{get;} public double Burial{get;} public int Variant{get;} public bool Upgraded{get;}
        public long DeathTick{get;} public long LandTick{get;} public long RevealTick{get;}
        public long InvulnerableUntilTick{get;}
        public long SinkTick{get;} public long ExpireTick{get;} public long DestroyedTick{get;}
        public PlayableEntityKind ImpactKind{get;} public bool IsAirborneKind=>Kind==PlayableEntityKind.Hawk||Kind==PlayableEntityKind.Skat;
        public bool HasGround=>LandTick>=0;
        public bool Damageable(long tick)=>Blocks(tick)&&tick>=InvulnerableUntilTick;
        public bool Blocks(long tick)=>HasGround&&tick>=LandTick&&tick<ExpireTick&&DestroyedTick<0;
        public PlayableWreckSnapshot(int id,PlayableOwner owner,PlayableEntityKind kind,NavPoint position,double heading,double radius,double deathHeight,double burial,int variant,long deathTick,long landTick,long revealTick,long sinkTick,long expireTick,long destroyedTick=-1,PlayableEntityKind impactKind=PlayableEntityKind.Tank,bool upgraded=false,long invulnerableUntilTick=-1,int physicalLayer=-1,NavPoint? deathPosition=null)
        {DeathPosition=deathPosition??position;PhysicalLayer=physicalLayer;InvulnerableUntilTick=invulnerableUntilTick<0?revealTick:invulnerableUntilTick;Upgraded=upgraded;Id=id;Owner=owner;Kind=kind;Position=position;Heading=heading;Radius=radius;DeathHeight=deathHeight;Burial=burial;Variant=variant;DeathTick=deathTick;LandTick=landTick;RevealTick=revealTick;SinkTick=sinkTick;ExpireTick=expireTick;DestroyedTick=destroyedTick;ImpactKind=impactKind;}
        public PlayableWreckSnapshot Destroy(long tick,PlayableEntityKind weapon)=>new PlayableWreckSnapshot(Id,Owner,Kind,Position,Heading,Radius,DeathHeight,Burial,Variant,DeathTick,LandTick,RevealTick,SinkTick,ExpireTick,tick,weapon,Upgraded,InvulnerableUntilTick,PhysicalLayer,DeathPosition);
        public PlayableWreckSnapshot WithoutLanding(long expire,double burstHeight)=>new PlayableWreckSnapshot(Id,Owner,Kind,Position,Heading,Radius,burstHeight,Burial,Variant,DeathTick,-1,LandTick,LandTick,expire,upgraded:Upgraded,invulnerableUntilTick:InvulnerableUntilTick,physicalLayer:PhysicalLayer);
    }
}
