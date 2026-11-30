using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public static class NativeAudioSettings
    {
        public const string Prefix="spacewars.audio.";
        private static float Get(string kind){float value=PlayerPrefs.GetFloat(Prefix+kind,1);return float.IsNaN(value)||float.IsInfinity(value)?1:Mathf.Clamp01(value);}
        private static void Set(string kind,float value){if(NativeSilentStartup.SuppressPlayback)return;NativePreferenceWriter.SetFloat(Prefix+kind,Mathf.Clamp01(value));}
        public static float Music{get=>Get("music");set=>Set("music",value);}
        public static float Effects{get=>Get("effects");set=>Set("effects",value);}
        public static float Weather => Get("weather");
        public static float Notifications{get=>Get("notifications");set=>Set("notifications",value);}
        public static float Voice{get=>Get("voice");set=>Set("voice",value);}
        public static bool BotVoiceEnabled { get => PlayerPrefs.GetInt(Prefix+"botVoiceEnabled", PlayerPrefs.GetInt(Prefix+"voiceEnabled",1))!=0; set { if(!NativeSilentStartup.SuppressPlayback)NativePreferenceWriter.SetInt(Prefix+"botVoiceEnabled",value?1:0); } }
        public static bool VoiceEnabled{get=>PlayerPrefs.GetInt(Prefix+"voiceEnabled",1)!=0;set{
            if(NativeSilentStartup.SuppressPlayback)return;
            bool oldBotSetting=BotVoiceEnabled;
            NativePreferenceWriter.Apply(()=>{
                if(!PlayerPrefs.HasKey(Prefix+"botVoiceEnabled"))PlayerPrefs.SetInt(Prefix+"botVoiceEnabled",oldBotSetting?1:0);
                PlayerPrefs.SetInt(Prefix+"voiceEnabled",value?1:0);
            });
        }}
        public static float UnitVoice => Get("unitVoice");
        public static bool UnitVoiceEnabled
        {
            get => PlayerPrefs.GetInt(Prefix+"unitVoiceEnabled",1)!=0;
            set { if(!NativeSilentStartup.SuppressPlayback) NativePreferenceWriter.SetInt(Prefix+"unitVoiceEnabled",value?1:0); }
        }
        public static void AddSliders(VisualElement content)
        {
            Add(content,"Музыка","music",Music);Add(content,"Эффекты","effects",Effects);Add(content,"Подтверждения и уведомления","notifications",Notifications);
            Add(content,"Громкость погоды","weather",Weather);
            var voice=new Toggle("Голосовые сигналы"){name="settings-audio-voice-enabled",value=VoiceEnabled};
            voice.RegisterValueChangedCallback(e=>VoiceEnabled=e.newValue);content.Add(voice);
            Add(content,"Громкость голоса","voice",Voice);
            var bots=new Toggle("Голоса ботов"){name="settings-audio-botVoice-enabled",value=BotVoiceEnabled};
            bots.RegisterValueChangedCallback(e=>BotVoiceEnabled=e.newValue);content.Add(bots);
            var units = new Toggle("Голоса юнитов"){name="settings-audio-unitVoice-enabled",value=UnitVoiceEnabled};
            units.RegisterValueChangedCallback(e => UnitVoiceEnabled = e.newValue);
            content.Add(units);
            Add(content,"Громкость голосов юнитов","unitVoice",UnitVoice);
        }
        private static void Add(VisualElement content,string label,string key,float current)
        {
            var slider=new Slider(label,0,1){name="settings-audio-"+key,value=current};
            var value=OrbitalTheme.Text(Mathf.RoundToInt(current*100)+"%","orbital-muted");value.AddToClassList("settings-value");
            slider.RegisterValueChangedCallback(e=>{Set(key,e.newValue);value.text=Mathf.RoundToInt(e.newValue*100)+"%";});content.Add(slider);content.Add(value);
        }
    }
}
