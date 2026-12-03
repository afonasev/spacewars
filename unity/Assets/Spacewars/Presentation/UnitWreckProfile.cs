using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
namespace Spacewars.Presentation
{
    [Serializable] public sealed class UnitWreckProfile
    {
        public string id="native-unit-wreck-v1";
        public int revision=4;
        public int burstTailTicks=8;
        public float burstSpacing=1.6f;
        public float hawkSpiralRadii,hawkBankDegrees,skatHoverBankDegrees,skatBankDegrees,skatDiveDegrees;
        public int skatSettleTicks;
        [SurfaceSetting("Unit wrecks","Visible lifetime","Game time after the destruction flash. Existing wrecks keep their captured duration.","s",.1f,120,.1f)]
        public float lifetimeSeconds=30;
        public IEnumerable<SurfaceParameter> Parameters()
        {
            foreach(var field in GetType().GetFields())
            {var a=field.GetCustomAttribute<SurfaceSettingAttribute>();if(a!=null)yield return new SurfaceParameter("visual.unitWreck."+field.Name,a.Group,a.Label,a.Description,a.Unit,a.Minimum,a.Maximum,a.Step,()=> (float)field.GetValue(this),v=>field.SetValue(this,v));}
        }
        public void Validate()
        {
            if(id!="native-unit-wreck-v1"||revision<1||burstTailTicks<1||!(burstSpacing>0))throw new ArgumentException("Invalid unit wreck identity");
            if (!(hawkSpiralRadii>0 && hawkSpiralRadii<float.PositiveInfinity &&
                  skatHoverBankDegrees>0 && skatHoverBankDegrees<90 && skatDiveDegrees>0 && skatDiveDegrees<90 && skatSettleTicks>0 &&
                  hawkBankDegrees>0 && hawkBankDegrees<90 && skatBankDegrees>0 && skatBankDegrees<90))
                throw new ArgumentException("Invalid aircraft wreck motion");
            foreach(var p in Parameters())if(float.IsNaN(p.Read())||float.IsInfinity(p.Read())||p.Read()<p.Minimum||p.Read()>p.Maximum)throw new ArgumentException("Invalid unit wreck setting: "+p.Path);
        }
        public static UnitWreckProfile Load()
        {var p=JsonUtility.FromJson<UnitWreckProfile>(Resources.Load<TextAsset>("UnitWreckProfile").text);p.Validate();return p;}
    }
}
