using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Spacewars.Simulation.Ai
{
    public enum AiMobilityClass { GroundVehicle, SmallGroundVehicle, Aircraft }
    [Serializable] public sealed class AiRosterDescriptorData
    {
        public PlayableEntityKind kind;
        public double reconWeight,lineWeight,supportWeight,scoutingUtility;
        public string[] targetTags;
        public AiMobilityClass mobility;
        public PlayableBuildingKind producer;
        public PlayableCommandKind productionCommand;
        public PlayableResearchKind[] unlockDependencies;
        public string exclusionReason;
    }
    public sealed class AiRosterCatalog
    {
        private static AiRosterDescriptorData Cruiser()=>new AiRosterDescriptorData {
            kind=PlayableEntityKind.Leviathan, mobility=AiMobilityClass.Aircraft, producer=PlayableBuildingKind.ExperimentalWorkshop,
            targetTags=new[]{"ground","building"}, unlockDependencies=Array.Empty<PlayableResearchKind>(), productionCommand=PlayableCommandKind.QueueLeviathan, lineWeight=1};
        private readonly AiRosterDescriptorData[] descriptors;
        public string Hash {get;}
        // The catalog owns private copies and every public descriptor accessor returns a deep copy.
        // Validate/hash the constant catalog once; never share caller-editable descriptor data.
        public static AiRosterCatalog Initial {get {using var measured=PerformanceProfile.Measure(ProfileStage.RosterAccess);return InitialCatalog.Value;}}
        private static class InitialCatalog
        {
            internal static readonly AiRosterCatalog Value=CreateInitial();
        }
        private static AiRosterCatalog CreateInitial()=>new AiRosterCatalog(new[]{
            Descriptor(PlayableEntityKind.Igla,0,0,1,0,AiMobilityClass.GroundVehicle,PlayableCommandKind.QueueIgla),
            Descriptor(PlayableEntityKind.Cerberus,0,1,0,0,AiMobilityClass.GroundVehicle,PlayableCommandKind.QueueCerberus),
            Descriptor(PlayableEntityKind.Explorer,1,1,0,1,AiMobilityClass.SmallGroundVehicle,PlayableCommandKind.QueueExplorer),
            Descriptor(PlayableEntityKind.Tank,0,1,0,0,AiMobilityClass.GroundVehicle,PlayableCommandKind.QueueTank),
            Descriptor(PlayableEntityKind.Shkval,0,0,1,0,AiMobilityClass.GroundVehicle,PlayableCommandKind.QueueShkval),
            new AiRosterDescriptorData{kind=PlayableEntityKind.Hawk,lineWeight=1,producer=PlayableBuildingKind.Hangar,productionCommand=PlayableCommandKind.QueueHawk,mobility=AiMobilityClass.Aircraft,targetTags=new[]{"air","ground","building"},unlockDependencies=Array.Empty<PlayableResearchKind>()},
            new AiRosterDescriptorData{kind=PlayableEntityKind.Skat,supportWeight=1,producer=PlayableBuildingKind.Hangar,
                productionCommand=PlayableCommandKind.QueueSkat,mobility=AiMobilityClass.Aircraft,
                targetTags=new[]{"repair"},unlockDependencies=Array.Empty<PlayableResearchKind>()}});
        private static AiRosterDescriptorData Descriptor(PlayableEntityKind kind,double recon,double line,double support,double scouting,AiMobilityClass mobility,PlayableCommandKind command)=>new AiRosterDescriptorData{
            kind=kind,reconWeight=recon,lineWeight=line,supportWeight=support,scoutingUtility=scouting,mobility=mobility,producer=PlayableUnitRules.ProducerFor(kind),
            productionCommand=command,targetTags=kind==PlayableEntityKind.Explorer?new[]{"air","ground","building"}:new[]{"ground","building"},unlockDependencies=new PlayableResearchKind[0]};
        public static IReadOnlyList<AiProfileField> Metadata {get;}=Array.AsReadOnly(Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>().Where(k=>PlayableUnitRules.Supported(k)&&k!=PlayableEntityKind.Leviathan&&k!=PlayableEntityKind.Cerberus&&k!=PlayableEntityKind.Igla).SelectMany(kind=>
            new[]{"reconWeight","lineWeight","supportWeight","scoutingUtility"}.Select(role=>new AiProfileField("roster."+kind+"."+role,"ИИ / Роли",kind+" / "+role,
                "Относительный вес роли; игровые характеристики берутся из gameplay catalog.","ratio",0,1,.05,InitialWeight(kind,role),false))).ToArray());
        private static double InitialWeight(PlayableEntityKind kind,string role)=>kind==PlayableEntityKind.Hawk?(role=="lineWeight"?1:0):kind==PlayableEntityKind.Explorer?(role=="reconWeight"||role=="lineWeight"||role=="scoutingUtility"?1:0):kind==PlayableEntityKind.Tank?(role=="lineWeight"?1:0):(role=="supportWeight"?1:0);
        public AiRosterCatalog(IEnumerable<AiRosterDescriptorData> input)
        {
            using var measured=PerformanceProfile.Measure(ProfileStage.RosterBuild);
            if(input==null)throw new ArgumentNullException(nameof(input));var list=input.Select(Copy).ToList();
            if(!list.Any(d=>d.kind==PlayableEntityKind.Leviathan))list.Add(Cruiser());
            else if(list.Any(d=>d.kind==PlayableEntityKind.Leviathan && d.exclusionReason=="Proving ground prototype"))
                list[list.FindIndex(d=>d.kind==PlayableEntityKind.Leviathan)] = Cruiser();
            if(!list.Any(d=>d.kind==PlayableEntityKind.Breacher))
                list.Add(new AiRosterDescriptorData { kind=PlayableEntityKind.Breacher, mobility=AiMobilityClass.GroundVehicle,
                    targetTags=new[]{"ground","building"}, unlockDependencies=Array.Empty<PlayableResearchKind>(),
                    exclusionReason="Proving ground prototype" });
            foreach(var entry in list.Where(d=>PlayableUnitRules.RequiresTierThree(d.kind)))
                if(entry.producer==(PlayableUnitRules.Aircraft(entry.kind)?PlayableBuildingKind.Hangar:PlayableBuildingKind.Factory))
                    entry.producer=PlayableBuildingKind.ExperimentalWorkshop;
            descriptors=list.OrderBy(d=>(int)d.kind).ToArray();
            if(descriptors.Select(d=>d.kind).Distinct().Count()!=descriptors.Length||!descriptors.Select(d=>d.kind).SequenceEqual(Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>().OrderBy(k=>(int)k)))throw new ArgumentException("Every playable kind needs one descriptor or documented exclusion.");
            foreach(var d in descriptors)
            {
                if(!Enum.IsDefined(typeof(AiMobilityClass),d.mobility)||d.targetTags==null||d.targetTags.Length==0||d.targetTags.Any(string.IsNullOrWhiteSpace)||d.targetTags.Distinct().Count()!=d.targetTags.Length||d.unlockDependencies==null||d.unlockDependencies.Distinct().Count()!=d.unlockDependencies.Length||d.unlockDependencies.Any(r=>!Enum.IsDefined(typeof(PlayableResearchKind),r)))throw new ArgumentException("Invalid roster metadata.");
                var weights=new[]{d.reconWeight,d.lineWeight,d.supportWeight,d.scoutingUtility};
                int i=0;foreach(var field in Metadata.Where(f=>f.Path.StartsWith("roster."+d.kind+".")))field.Validate(weights[i++]);
                if(string.IsNullOrWhiteSpace(d.exclusionReason)&&(!PlayableUnitRules.Supported(d.kind)||d.reconWeight+d.lineWeight+d.supportWeight<=0||d.producer!=PlayableUnitRules.ProducerFor(d.kind)||d.productionCommand!=Command(d.kind)))throw new ArgumentException("Missing role or production adapter.");
            }
            Hash=AiProfile.Digest(string.Join("\n",descriptors.Where(d=>PlayableUnitRules.Supported(d.kind)).Select(d=>d.kind+"|"+d.mobility+"|"+d.producer+"|"+d.productionCommand+"|"+string.Join(",",d.targetTags.OrderBy(t=>t,StringComparer.Ordinal))+"|"+string.Join(",",d.unlockDependencies.OrderBy(r=>(int)r))+"|"+(d.exclusionReason??"")+"|"+string.Join(",",new[]{d.reconWeight,d.lineWeight,d.supportWeight,d.scoutingUtility}.Select(x=>x.ToString("R",CultureInfo.InvariantCulture))))));
        }
        public AiRosterDescriptorData[] CopyData()=>descriptors.Select(Copy).ToArray();
        public AiRosterDescriptorData For(PlayableEntityKind kind)=>Copy(descriptors.Single(d=>d.kind==kind));
        // Scalar queries retain private ownership without allocating detached metadata.
        private AiRosterDescriptorData DescriptorFor(PlayableEntityKind kind)
        {
            foreach(var descriptor in descriptors)if(descriptor.kind==kind)return descriptor;
            throw new InvalidOperationException("Sequence contains no matching element");
        }
        public double LineWeight(PlayableEntityKind kind)=>DescriptorFor(kind).lineWeight;
        public double SupportWeight(PlayableEntityKind kind)=>DescriptorFor(kind).supportWeight;
        public double ReconWeight(PlayableEntityKind kind)=>DescriptorFor(kind).reconWeight;
        public bool Targets(PlayableEntityKind kind,string tag)=>Array.IndexOf(DescriptorFor(kind).targetTags,tag)>=0;
        public static PlayableCommandKind Command(PlayableEntityKind kind)=>PlayableUnitRules.ProductionCommand(kind);
        public static bool IsProduction(PlayableCommandKind command)=>PlayableUnitRules.ProductionKind(command).HasValue;
        // Decode authoritative command-kind terms first. Exclusions cannot alias another
        // producer command or turn a non-production action into a unit order.
        public AiRosterDescriptorData Production(PlayableCommandKind command)
        {
            var kind=PlayableUnitRules.ProductionKind(command);if(!kind.HasValue)return null;
            var d=For(kind.Value);return string.IsNullOrWhiteSpace(d.exclusionReason)?d:null;
        }
        public double CreditCost(PlayableEntityKind kind,PlayableProfile gameplay)
        {For(kind);return PlayableUnitRules.Cost(gameplay,kind);}
        public int PopulationCost(PlayableEntityKind kind,PlayableProfile gameplay)
        {For(kind);return PlayableUnitRules.Population(gameplay,kind);}
        public double ProductionSeconds(PlayableEntityKind kind,PlayableProfile gameplay)
        {For(kind);return PlayableUnitRules.Duration(gameplay,kind);}
        private static AiRosterDescriptorData Copy(AiRosterDescriptorData d)
        {if(d==null)throw new ArgumentException("Null descriptor.");return new AiRosterDescriptorData{kind=d.kind,reconWeight=d.reconWeight,lineWeight=d.lineWeight,supportWeight=d.supportWeight,scoutingUtility=d.scoutingUtility,mobility=d.mobility,producer=d.producer,productionCommand=d.productionCommand,targetTags=d.targetTags?.ToArray(),unlockDependencies=d.unlockDependencies?.ToArray(),exclusionReason=d.exclusionReason};}
    }
}
