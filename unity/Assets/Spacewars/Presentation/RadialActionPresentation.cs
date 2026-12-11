using System;
using System.Linq;
using System.Collections.Generic;
using Spacewars.Simulation;

namespace Spacewars.Presentation
{
    // Pure owner-projection presentation. Commands and gesture eligibility stay in WorldActions.
    public sealed class RadialActionPresentation
    {
        public string Title,Description,Note,Artwork;
        public string[] Stats=Array.Empty<string>();
        public bool Upgrade,AssignmentComplete,ShowDescriptionInCompact;
        public double? ResearchCost;
        public bool IsResearch=>ResearchCost.HasValue;
        public int? Count;public int AddCount,RemoveCount,ResultCount;
        public RadialCompositionItem[] Composition=Array.Empty<RadialCompositionItem>();
        static string N(double n)=>n.ToString("0.##");
        public static bool Upgraded(PlayableEntityKind kind,IEnumerable<PlayableResearchOrderSnapshot> research,PlayableProfile p=null)=>kind!=PlayableEntityKind.Breacher&&kind!=PlayableEntityKind.Leviathan&&kind!=PlayableEntityKind.Igla&&kind!=PlayableEntityKind.Cerberus&&kind!=PlayableEntityKind.Skat&&research?.Any(r=>r.Complete&&r.Kind==(kind==PlayableEntityKind.Tank&&p?.TypedCombat==true?PlayableResearchKind.TankHull:Specialization(kind)))==true;
        public static PlayableResearchKind Specialization(PlayableEntityKind kind)=>kind==PlayableEntityKind.Tank?PlayableResearchKind.TankChassis:kind==PlayableEntityKind.Explorer?PlayableResearchKind.ExplorerAssaultGuns:kind==PlayableEntityKind.Shkval?PlayableResearchKind.ShkvalGuidance:PlayableResearchKind.HawkSalvoSystems;
        internal static bool UnitDisplaysLast(PlayableEntityKind kind)=>kind==PlayableEntityKind.Cerberus;
        internal static int UnitDisplayOrder(PlayableEntityKind kind)=>UnitDisplaysLast(kind)?int.MaxValue:(int)kind;
        public static string UnitArtwork(PlayableEntityKind kind,bool upgraded,bool rocketLauncher=false)=>kind==PlayableEntityKind.Breacher?"breacher":kind==PlayableEntityKind.Leviathan?"leviathan":kind==PlayableEntityKind.Igla?"igla":kind==PlayableEntityKind.Cerberus?"cerberus":rocketLauncher?ModelPortrait.RocketLauncherArtwork:kind==PlayableEntityKind.Skat?"skat":kind==PlayableEntityKind.Tank?(upgraded?"tankHybridUpgraded":"tankHybrid"):kind==PlayableEntityKind.Explorer?(upgraded?"explorerUpgraded":"explorer"):kind==PlayableEntityKind.Shkval?(upgraded?"shkval-guidance-3":"shkval"):(upgraded?"hawkUpgraded":"hawk");
        public static string ResearchArtwork(PlayableResearchKind kind)
        {
            if(kind is PlayableResearchKind.TankChassis or PlayableResearchKind.TankHull or PlayableResearchKind.HawkSalvoSystems or PlayableResearchKind.HawkWarheads)
                return OrbitalPrecision.ResearchGlyph(kind);
            foreach(var unit in new[]{PlayableEntityKind.Explorer,PlayableEntityKind.Shkval})if(Specialization(unit)==kind)return UnitArtwork(unit,true);
            return OrbitalPrecision.ResearchGlyph(kind);
        }
        public static bool ResearchUsesUpgradeMark(PlayableResearchKind kind)=>PlayableResearchRules.Local(kind)||
            kind==PlayableResearchKind.TankChassis||kind==PlayableResearchKind.ExplorerAssaultGuns||kind==PlayableResearchKind.ExplorerRocketLauncher||
            kind==PlayableResearchKind.ShkvalGuidance||kind==PlayableResearchKind.HawkSalvoSystems||kind==PlayableResearchKind.TankHull||kind==PlayableResearchKind.HawkWarheads||kind==PlayableResearchKind.IglaPiercing;
        static string[] Lines(string text)=>text.Split('\n').Where(s=>!string.IsNullOrWhiteSpace(s)).ToArray();
        static void Describe(RadialActionPresentation card,string text)
        {
            var lines=Lines(text);card.Title=lines[0];card.Description=lines.Length>1?lines[1]:"";
            card.Stats=lines.Skip(2).Where(s=>!s.StartsWith("Стоимость:")&&s!="Бесплатно").ToArray();
        }
        public static OfflinePadAction[] Decorate(OfflinePadAction[] actions,PlayableSnapshot view,PlayableProfile p,PlayableBuildingSnapshot building=null,bool free=false)
        {
            foreach(var a in actions)
            {
                var c=new RadialActionPresentation{Title=a.Label,Description=a.Detail};a.Presentation=c;
                string id=a.Sector.Id;
                if(a.Sector.Hold=="repeat")
                {
                    var kind=a.HoldCommand?.Unit??(PlayableEntityKind)Enum.Parse(typeof(PlayableEntityKind),id.Split(':').Last(),true);string text=PlayableMenuDescriptions.Unit(p,kind,view.OwnerResearch,freeEconomy:free,healthMultiplier:view.OwnerHealthMultiplier);
                    Describe(c,text);c.Artwork=UnitArtwork(kind,Upgraded(kind,view.OwnerResearch,p),kind==PlayableEntityKind.Explorer&&view.OwnerResearch.Any(r=>r.Complete&&r.Kind==PlayableResearchKind.ExplorerRocketLauncher));c.Upgrade=Upgraded(kind,view.OwnerResearch,p);
                    c.Note=a.Detail.StartsWith(text)?a.Detail.Substring(text.Length).Trim(' ','·','\n'):null;
                }
                else if(id.StartsWith("build:"))
                {
                    var kind=(PlayableBuildingKind)Enum.Parse(typeof(PlayableBuildingKind),id.Split(':').Last());
                    double hp=PlayableMenuDescriptions.PlannedBuildingHealth(p,kind,view);
                    Describe(c,PlayableMenuDescriptions.Building(p,kind,freeEconomy:free,maxHealth:hp));c.Artwork=OrbitalPrecision.BuildingGlyph(kind);
                    var defense=PlayableMenuDescriptions.DefenseStats(p,kind,view.OwnerResearch);
                    if(defense.Length>0)c.Stats=c.Stats.Concat(defense).ToArray();
                    if(!a.Sector.Enabled)c.Note=string.Join("\n",a.BlockedReasons);
                }
                else if(id.EndsWith(":repair")&&building!=null)
                {
                    c.Description=building.PrivateState?.Lifecycle?.Repairing==true?"Остановить восстановление здания.":"Восстановить повреждённое здание.";
                    var life=building.PrivateState?.Lifecycle;
                    string health="Здоровье: "+N(building.Health)+" / "+N(TerritoryRules.MaximumHealth(p,building));
                    c.Stats=life?.Repairing==true&&!free ? new[]{health,"Осталось оплатить: "+OfflinePadAction.RepairCredits(life.RepairAllocation)+" кр."} : new[]{health};
                    c.Note=life?.Repairing==true||!a.Sector.Enabled?a.Detail:free?"":"Восстановление оплачивается по мере ремонта.";
                }
                else if(id.EndsWith(":sale")&&building!=null)
                {
                    bool center=TerritoryRules.Center(building.Kind);
                    c.Description=center?"Удалит этот центр и все зависимые здания.":"Удалит выбранное здание.";
                    if(center&&building.PrivateState?.Lifecycle?.LastCenter==true)c.Note="Последний центр: продажа приведёт к поражению.";
                    if(!a.Sector.Enabled)c.Note=building.PrivateState?.Lifecycle?.SaleBlockedReason??"Продажа недоступна: здание в бою.";
                    c.Stats=a.Price.HasValue?new[]{"Возврат: "+N(a.Price.Value)+" кредитов"}:Array.Empty<string>();
                }
                else if(id=="rally")c.Description="Новые юниты направятся к указанной точке после выпуска.";
                else if(id.EndsWith(":producer-upgrade"))
                {
                    var detail=PlayableMenuDescriptions.LocalBuildingUpgrade(p,building.Kind);
                    c.Artwork=OrbitalPrecision.BuildingArtwork(building.Kind,true);c.Upgrade=true;c.Description=detail.Description;
                    c.Stats=detail.Stats.Append("Время: "+N(free?p.ProvingGroundActionSeconds:p.ProducerUpgradeSeconds(building.Kind))+" с").ToArray();c.Note=a.Detail.Split('\n').Last();
                }
                else if(id.EndsWith(":upgrade"))
                {
                    var detail=PlayableMenuDescriptions.LocalBuildingUpgrade(p,building.Kind);
                    c.Artwork="refineryUpgraded";c.Upgrade=true;c.Description=detail.Description;
                    c.Stats=detail.Stats.Append("Исследование: "+N(free?p.ProvingGroundActionSeconds:p.RefineryUpgradeSeconds)+" с").ToArray();
                    c.Note=a.Detail.Split('\n').Last();
                }
                else if(building?.Kind==PlayableBuildingKind.ScientificCenter)
                {
                    var kind=id.EndsWith(":tank-chassis")?PlayableResearchKind.TankChassis:id.EndsWith(":explorer-assault-guns")?PlayableResearchKind.ExplorerAssaultGuns:id.EndsWith(":shkval-guidance")?PlayableResearchKind.ShkvalGuidance:(PlayableResearchKind)Enum.Parse(typeof(PlayableResearchKind),id.Split(':').Last());
                    c.Description=PlayableResearchRules.Description(p,kind);c.ShowDescriptionInCompact=true;c.ResearchCost=PlayableResearchRules.Cost(p,kind);
                    c.Artwork=ResearchArtwork(kind);c.Upgrade=ResearchUsesUpgradeMark(kind);
                    c.Stats=PlayableMenuDescriptions.ResearchCardStats(p,kind,view.OwnerResearch,free,view.OwnerHealthMultiplier);
                    var availability=view.ResearchAvailability.FirstOrDefault(r=>r.Kind==kind);c.Note=a.Sector.Enabled?"Доступно к исследованию":a.Detail.Split('\n').Last();
                }
            }
            return actions;
        }
    }
}
