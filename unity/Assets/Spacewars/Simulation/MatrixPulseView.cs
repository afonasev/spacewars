namespace Spacewars.Simulation
{
    public readonly struct MatrixPulseView
    {
        public readonly NavLocation Center;
        public readonly double Progress;
        public readonly bool Fired;
        public MatrixPulseView(NavLocation center,double progress,bool fired)
        { Center=center; Progress=progress; Fired=fired; }
    }

    public readonly struct MatrixImpactView
    {
        public const double Duration = .44;
        public readonly BallisticPoint Direction;
        public readonly double Age;
        public MatrixImpactView(BallisticPoint direction,double age){Direction=direction;Age=age;}
    }

    public readonly struct MatrixUnitView
    {
        public readonly int Id;
        public readonly double Remaining, HitAge;
        public readonly System.Collections.Generic.IReadOnlyList<MatrixImpactView> Impacts;
        public MatrixUnitView(int id,double remaining,double hitAge,MatrixImpactView[] impacts=null)
        { Id=id; Remaining=remaining; HitAge=hitAge; Impacts=System.Array.AsReadOnly(impacts??System.Array.Empty<MatrixImpactView>()); }
    }
}
