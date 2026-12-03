using System.Collections.Generic;
using Spacewars.Simulation;
namespace Spacewars.Presentation
{
    // Stable authored vocabulary; keys also name packaged, offline speech clips.
    public static class SpokenSignalCatalog
    {
        public const string NuclearLaunchKey="system-nuclear-launch";
        public static readonly IReadOnlyDictionary<string,string> Phrases=new Dictionary<string,string>{
            {"system-matrix-activated","Активирована защитная матрица"},{NuclearLaunchKey,"Запущена ядерная ракета"},{"system-building-attacked","Здание атаковано"},{"system-units-attacked","Юниты атакованы"},
            {"system-building-ready","Здание готово"},{"system-unit-ready","Юнит готов"},{"system-research-ready","Исследование готово"},
            {"system-unit-captured","Юнит захвачен"},{"system-mine-captured","Шахта захвачена"},{"system-mine-depleted","Шахта истощена"},{"system-relay-lost","Вышка потеряна"},
            {"system-relay-captured","Вышка захвачена"},
            {"system-domination","Доминирование"},{"system-domination-lost","Доминирование прервано"},
            {"system-domination-ninety","Внимание! До полного доминирования 90 секунд"},
            {"system-domination-ten","Внимание! До полного доминирования 10 секунд"},
            {"system-mine-hit","Мина!"},{"system-mine-triggered","Мина сработала"},{"system-upgrade-ready","Улучшение готово"},
            {"system-army-limit","Лимит армии"},{"system-credits-needed","Нет кредитов"},{"system-exit-blocked","Выход заблокирован"},
            {"ally-attack","Атаковать!"},{"ally-defend","Защищать!"},{"ally-recon","Разведать!"},
            {"ally-advance","Выдвигаюсь"},{"ally-engage","Вступил в бой с противником!"},{"ally-raid","Начинаю рейд"},
            {"ally-retreat","Отступаю"},{"ally-need-defense","Нужна защита!"}};
        public static string Key(MatchEventKind kind)
        {
            switch(kind){
                case MatchEventKind.MatrixActivated:return "system-matrix-activated";
                case MatchEventKind.NuclearLaunch:return NuclearLaunchKey;
                case MatchEventKind.BuildingAttacked:return "system-building-attacked";
                case MatchEventKind.UnitsAttacked:return "system-units-attacked";
                case MatchEventKind.BuildingCompleted:return "system-building-ready";
                case MatchEventKind.UnitReady:return "system-unit-ready";
                case MatchEventKind.ResearchCompleted:return "system-research-ready";
                case MatchEventKind.UnitCaptured:return "system-unit-captured";
                case MatchEventKind.MineCaptured:return "system-mine-captured";
                case MatchEventKind.MineDepleted:return "system-mine-depleted";
                case MatchEventKind.RelayControlLost:return "system-relay-lost";
                case MatchEventKind.RelayCaptured:return "system-relay-captured";
                case MatchEventKind.DominationGained:return "system-domination";
                case MatchEventKind.DominationLost:return "system-domination-lost";
                case MatchEventKind.DominationNinety:return "system-domination-ninety";
                case MatchEventKind.DominationTen:return "system-domination-ten";
                case MatchEventKind.MineHit:return "system-mine-hit";
                case MatchEventKind.MineTriggered:return "system-mine-triggered";
                case MatchEventKind.UpgradeCompleted:return "system-upgrade-ready";
                case MatchEventKind.ProductionCapacity:return "system-army-limit";
                case MatchEventKind.ProductionCredits:return "system-credits-needed";
                case MatchEventKind.ProductionExit:return "system-exit-blocked";
                default:return null;
            }
        }
        public static string Key(TeamSignalKind kind)=>kind==TeamSignalKind.Attack?"ally-attack":kind==TeamSignalKind.Defend?"ally-defend":"ally-recon";
        internal static bool IsUrgent(string key)=>key is NuclearLaunchKey or "system-matrix-activated" or "system-domination-ninety" or "system-domination-ten";
        internal static bool IsDomination(string key)=>key.StartsWith("system-domination",System.StringComparison.Ordinal);
        // Categorical urgency, not designer balance: loss/mine hit > combat > coordination > completion.
        public static int Priority(MatchEventKind kind)=>IsUrgent(Key(kind))?5:kind is MatchEventKind.RelayCaptured or MatchEventKind.DominationGained or MatchEventKind.DominationLost?4:kind==MatchEventKind.MineHit||kind==MatchEventKind.UnitCaptured||kind==MatchEventKind.MineCaptured||kind==MatchEventKind.RelayControlLost?4:
            kind==MatchEventKind.BuildingAttacked||kind==MatchEventKind.UnitsAttacked?3:kind==MatchEventKind.BuildingCompleted||kind==MatchEventKind.UnitReady||kind==MatchEventKind.ResearchCompleted||kind==MatchEventKind.UpgradeCompleted?1:2;
    }
}
