using System;
namespace Spacewars.Simulation
{
    public readonly struct LeviathanSweep
    {
        public const int Pairs=4;
        public const double MountSide=.57, MountForward=.30, MountHeight=.34, BarrelLength=.65;
        public readonly NavPoint Center;
        public readonly double Heading, Phase;
        public LeviathanSweep(NavPoint center,double heading,double phase)
        {Center=center;Heading=heading;Phase=phase;}

        public NavPoint Offset(NavPoint origin,double forward,double left)
        {
            double x=Math.Cos(Heading),z=Math.Sin(Heading);
            return new NavPoint(origin.X+x*forward-z*left,origin.Z+z*forward+x*left);
        }
        public NavPoint Aim(double width,int side,double phase)=>
            Offset(Center,0,(side==0?1:-1)*width*(.5-Math.Min(3,Math.Max(0,phase))/3));
    }
}
