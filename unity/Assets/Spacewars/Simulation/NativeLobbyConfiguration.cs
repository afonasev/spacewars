using System;
using System.Linq;
using System.Collections.Generic;
using Spacewars.Simulation.Ai;

namespace Spacewars.Simulation
{
    [Serializable]
    public sealed class NativeLobbyParticipant
    {
        public string Name;
        public int Team, Color;
        public int HealthBonusPercent;
        public bool Human;
        // Presentation slot: -1 means no bot camera (humans are normalized to a mandatory slot).
        public int ScreenSlot=-1;
        // Zero is the mixed mouse/keyboard seat; positive values are exact InputSystem device IDs.
        public int DeviceId;
        public AiDifficulty Difficulty = AiDifficulty.Fighter;
        public NativeLobbyParticipant Copy() => (NativeLobbyParticipant)MemberwiseClone();
    }
    // Current authored mode: two opposing seats, one human and a configured native AI.
    // Names/paint are presentation identity; teams must preserve the two-owner hostility contract.
    [Serializable]
    public sealed class NativeLobbyConfiguration
    {
        public List<NativeLobbyParticipant> Participants;
        public bool Domination = true;
        public bool NetworkRoom;
        public bool NetworkObservers;
        public bool Spectator => Participants != null && Participants.All(p => !p.Human);
        public void InitializeParticipants()
        {
            if(Participants != null)return;
            Participants=new List<NativeLobbyParticipant>();
            if(AntennaCity){
                for(int i=0;i<6;i++)Participants.Add(new NativeLobbyParticipant{Name=i==0&&HumanPresent?HumanName:"ИИ",Human=i==0&&HumanPresent,Team=i+1,Color=i,Difficulty=Difficulty});
                return;
            }
            if(CrimsonGrove || DeafMirror){
                for(int i=0;i<8;i++)Participants.Add(new NativeLobbyParticipant{Name=i==0&&HumanPresent?HumanName:"ИИ",Human=i==0&&HumanPresent,Team=DeafMirror?i/4+1:i+1,Color=i,Difficulty=Difficulty});
                return;
            }
            if(WhiteMeridian || Nereida || ThermalRift){
                for(int i=0;i<4;i++)Participants.Add(new NativeLobbyParticipant{Name=i==0&&HumanPresent?HumanName:"ИИ",Human=i==0&&HumanPresent,Team=i/2+1,Color=i,Difficulty=Difficulty});
                return;
            }
            if(MossHighland){
                for(int i=0;i<4;i++)Participants.Add(new NativeLobbyParticipant{Name=i==0&&HumanPresent?HumanName:"ИИ",Human=i==0&&HumanPresent,Team=i+1,Color=i,Difficulty=Difficulty});
                return;
            }
            if(AiTestMap)
            {
                for(int i=0;i<Spacewars.Simulation.AiTestMap.Capacity;i++)Participants.Add(new NativeLobbyParticipant{Name="ИИ",Team=i+1,Color=i,Difficulty=Difficulty});
                return;
            }
            if(HumanPresent)Participants.Add(new NativeLobbyParticipant{Name=HumanName,Human=true,Team=Foundry?1:HumanTeam,Color=Foundry?0:HumanColor});
            if(Foundry)for(int i=1;i<6;i++)Participants.Add(new NativeLobbyParticipant{Name="ИИ",Team=i<3?1:2,Color=i,Difficulty=Difficulty});
            else if(AiPresent)Participants.Add(new NativeLobbyParticipant{Name="ИИ",Team=AiTeam,Color=AiColor,Difficulty=Difficulty});
        }
        public string AddParticipant(bool human,int deviceId,int capacity)
        {
            InitializeParticipants();
            if(human && Participants.Any(p=>p.Human&&p.DeviceId==deviceId))return "Этот контроллер уже назначен участнику.";
            if(Participants.Count>=capacity)return "Все места заняты. Удалите участника, чтобы освободить место.";
            if(human&&Participants.Count(p=>p.Human)>=4)return "Доступно до четырёх локальных игроков.";
            int color=Enumerable.Range(0,ColorHex.Length).First(c=>Participants.All(p=>p.Color!=c));
            int team=NextParticipantTeam(capacity);
            Participants.Add(new NativeLobbyParticipant{Name=human?"Игрок "+(Participants.Count(p=>p.Human)+1):"ИИ",Human=human,DeviceId=deviceId,Color=color,Team=team,Difficulty=Difficulty});
            return null;
        }
        private int NextParticipantTeam(int capacity)
        {
            if(DeafMirror)return Enumerable.Range(1,2).OrderBy(t=>Participants.Count(p=>p.Team==t)).First();
            bool crossings=capacity==4&&!AntennaCity&&!MossHighland&&!BasaltCrown&&!WhiteMeridian;
            if(!Foundry&&!WhiteMeridian&&!crossings)return Enumerable.Range(1,8).First(team=>Participants.All(p=>p.Team!=team));
            if(crossings){
                var teams=Participants.Select(p=>p.Team).Distinct().ToList();
                while(teams.Count<2)teams.Add(Enumerable.Range(1,8).First(t=>!teams.Contains(t)));
                return teams.Where(t=>Participants.Count(p=>p.Team==t)<2).OrderBy(t=>Participants.Count(p=>p.Team==t)).ThenBy(t=>t).First();
            }
            int previous=Participants.Count==0?0:Participants[Participants.Count-1].Team;
            // Foundry is authored for two teams. Fill an available opposing team first,
            // without rewriting manual choices or exceeding a team's share of the map.
            return Enumerable.Range(1,2).Where(team=>Participants.Count(p=>p.Team==team)<capacity/2)
                .OrderBy(team=>team==previous).ThenBy(team=>Participants.Count(p=>p.Team==team)).ThenBy(team=>team).First();
        }
        public bool Foundry;
        public bool AiTestMap;
        public bool CrimsonGrove;
        public bool AntennaCity;
        public bool DeafMirror;
        public bool Nereida;
        public bool ThermalRift;
        public bool BasaltCrown;
        public bool MossHighland;
        public bool WhiteMeridian;
        public bool NullDock;
        public string HumanName = "Игрок 1";
        public string AiName = "ИИ";
        public int HumanTeam = 1, AiTeam = 2;
        public int HumanColor = 0, AiColor = 1;
        public bool HumanPresent = true, AiPresent = true;
        public const int Seed = 19092026; // Explicit legacy diagnostic fixture seed only.
        public AiDifficulty Difficulty = AiDifficulty.Fighter;
        public bool HasExplicitSeed;
        public int ExplicitSeed;
        public int ResolveSeed()=>AiMatchSeed.Resolve(HasExplicitSeed?(int?)ExplicitSeed:null);
        public string DifficultyLabel=>DifficultyNames[(int)Difficulty];
        public static readonly int[] HealthBonusOptions = { 0, 10, 25, 50 };
        public static readonly string[] DifficultyNames = { "Кадет", "Боец", "Ветеран", "Эксперт", "Читер" };
        public static readonly string[] ColorNames = { "Голубой", "Красный", "Лайм", "Жёлтый", "Фиолетовый", "Оранжевый", "Мятный", "Белый" };
        public static readonly string[] ColorHex = { "#59d8ff", "#ff5a73", "#a8ff53", "#ffd34e", "#c682ff", "#ff9e58", "#54f0c4", "#f1f1f1" };
        public int Capacity(PlayableProfile profile) => profile.AuthoredMap is ThreeCrossingsMap ? 4 : profile.AuthoredMap == null ? 0 : profile.AuthoredMap.Sites(profile).Count(s => s.Kind == PlayableBuildingKind.Headquarters);
        public int LobbyCapacity(PlayableProfile profile) => profile.AuthoredMap is ThreeCrossingsMap ? 2 : Capacity(profile);
        public string ValidateLobby(PlayableProfile profile, bool keyboardConnected, bool mouseConnected)
        {
            if (Participants != null && Participants.Count < 2)
                return "Добавьте не менее двух участников.";
            if (profile.AuthoredMap is ThreeCrossingsMap && Participants?.Count > LobbyCapacity(profile))
                return "Переправа доступна только для матча 1×1.";
            return Validate(profile, keyboardConnected, mouseConnected);
        }

        public string Validate(PlayableProfile profile, bool keyboardConnected, bool mouseConnected)
        {
            if(Participants!=null)
            {
                if(Participants.Any(p=>p==null))return "Укажите участников матча.";
                if(profile.AuthoredMap is ThreeCrossingsMap&&(Participants.Count<2||Participants.Count>4||Participants.GroupBy(p=>p.Team).Count()!=2||Participants.GroupBy(p=>p.Team).Any(g=>g.Count()>2)))return "Для Переправы нужны 1×1, 1×2 или 2×2.";
                if(profile.AuthoredMap is DeafMirrorMap&&(Participants.Any(p=>p.Team!=1&&p.Team!=2)||Participants.GroupBy(p=>p.Team).Any(g=>g.Count()>4)))
                    return "В каждой из двух команд может быть до четырёх игроков.";
                if(Participants.Count<2)return "Добавьте не менее двух участников.";
                if(Participants.Count>Capacity(profile))return "Состав превышает вместимость карты. Освободите лишние места.";
                if(Participants.Any(p=>p==null||p.Human&&(string.IsNullOrWhiteSpace(p.Name)||p.Name.Trim().Length>24)))return "Укажите имена участников: не более 24 символов.";
                if(Participants.Any(p=>Array.IndexOf(HealthBonusOptions,p.HealthBonusPercent)<0))return "Выберите бонус здоровья участника.";
                if(Participants.Any(p=>p.Team<1||p.Team>8))return "Команда: от 1 до 8.";
                if(Participants.Select(p=>p.Team).Distinct().Count()<2)return "На карте нужны две противоборствующие команды.";
                if(Participants.Any(p=>p.Color<0||p.Color>=ColorHex.Length)||Participants.Select(p=>p.Color).Distinct().Count()!=Participants.Count)return "Каждому участнику нужен уникальный цвет.";
                if(Participants.Any(p=>!Enum.IsDefined(typeof(AiDifficulty),p.Difficulty)))return "Выберите сложность каждого ИИ.";
                if(NetworkRoom)return null; // The room validates the independent device bindings.
                var humans=Participants.Where(p=>p.Human).ToArray();
                if(humans.Length>4||humans.Select(p=>p.DeviceId).Distinct().Count()!=humans.Length)return "Назначьте каждому игроку отдельное устройство.";
                if(humans.Any(p=>p.DeviceId==0)&&(!keyboardConnected||!mouseConnected))return "Ожидание мыши и клавиатуры Игрока 1.";
                return null;
            }
            if (!Enum.IsDefined(typeof(AiDifficulty),Difficulty)) return "Выберите сложность ИИ.";
            if (Capacity(profile) != (profile.AuthoredMap is ThreeCrossingsMap?4:Foundry?6:2)) return "Карта не соответствует составу матча.";
            if (!HumanPresent || !Foundry&&!AiPresent) return "Заполните оба игровых места.";
            if (string.IsNullOrWhiteSpace(HumanName)) return "Укажите имена обоих участников.";
            if (HumanName.Trim().Length > 24) return "Имя: не более 24 символов.";
            if (HumanTeam < 1 || HumanTeam > 8 || AiTeam < 1 || AiTeam > 8) return "Команда: от 1 до 8.";
            if (!Foundry && HumanTeam == AiTeam) return "На карте нужны две противоборствующие команды.";
            if (HumanColor < 0 || HumanColor >= ColorHex.Length || AiColor < 0 || AiColor >= ColorHex.Length) return "Выберите цвет из палитры.";
            if (!Foundry && HumanColor == AiColor) return "Каждому участнику нужен уникальный цвет.";
            if (!keyboardConnected || !mouseConnected) return "Ожидание мыши и клавиатуры Игрока 1.";
            return null;
        }
        private string[] matchNames;
        // Match-only identity; never changes the lobby draft or simulation random stream.
        public void PrepareMatchNames()
        {
            int count=Participants?.Count??(Foundry?6:2);
            var callsigns=NativeBotNames.Draw(count);
            matchNames=new string[count];
            for(int i=0;i<count;i++)
            {
                bool human=Participants!=null?Participants[i].Human:i==0;
                var difficulty=Participants!=null?Participants[i].Difficulty:Difficulty;
                matchNames[i]=human?(Participants!=null?Participants[i].Name.Trim():MatchHumanName):callsigns[i]+" ("+DifficultyNames[(int)difficulty]+")";
            }
        }
        public string ParticipantName(int slot)=>matchNames!=null?matchNames[slot]:Participants!=null&&slot<Participants.Count?(Participants[slot].Human?Participants[slot].Name.Trim():"ИИ"):slot==0?MatchHumanName:"ИИ";
        public int ParticipantColor(int slot)=>Participants!=null&&slot<Participants.Count?Participants[slot].Color:Foundry?slot:slot==0?HumanColor:AiColor;
        public NativeLobbyConfiguration Copy()
        {
            var copy=(NativeLobbyConfiguration)MemberwiseClone();
            copy.Participants=Participants?.Select(p=>p.Copy()).ToList();
            if(copy.Participants!=null&&!copy.NetworkRoom)NativeScreenLayout.Normalize(copy);
            copy.matchNames=(string[])matchNames?.Clone();return copy;
        }
        public string MatchHumanName => HumanName.Trim();
        public string MatchAiName => ParticipantName(Participants!=null?Math.Max(0,Participants.FindIndex(p=>!p.Human)):1);
    }
}
