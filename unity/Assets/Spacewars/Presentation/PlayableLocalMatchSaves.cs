using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private Button pauseSaveMatch;
        private VisualElement saveSlotsPage;
        private Texture2D savedMapTexture;
        private LocalMatchSaveLibrary saveLibrary;
        private bool saveSlotBusy;

        private LocalMatchSaveLibrary LocalSaves => saveLibrary ??=
            new LocalMatchSaveLibrary(Path.Combine(Application.persistentDataPath,"Saves"));

        private bool CanSaveLocalMatch =>
            runtime != null && !runtime.IsStopped && runtime.Result == null && !preparing && !restarting &&
            !returningToLobby && !quitting && !inLobby && !LanMatch && !RemoteMatch &&
            replayPlayback == null && campaignConfiguration == null && provingGround == null &&
            !spectatorMode && matchSetup?.NetworkRoom == false && matchSetup?.Participants?.Count(p=>p.Human)==1 &&
            runtime.MatchConfiguration != null &&
            SurrenderSeat.view is { Outcome: PlayableMatchOutcome.Playing, OwnerEliminated: false };

        private void ShowSaveMatchSlots()
        {
            if(CanSaveLocalMatch&&menuPaused&&childMenu==null)ShowMatchSlots(saving:true);
        }

        private void ShowLoadMatchSlots()
        {
            if(inLobby&&!preparing&&saveSlotsPage==null)ShowMatchSlots(saving:false);
        }

        private void ShowMatchSlots(bool saving)
        {
            if(!saving)
            {
                if(nativeMainMenu?.ScreenRoot!=null)nativeMainMenu.ScreenRoot.style.display=DisplayStyle.None;
                menuScreen.style.display=DisplayStyle.None;
            }

            var page=saveSlotsPage=LobbyPage(saving?"save-match-slots":"load-match-slots", artwork: !saving);
            page.RegisterCallback<DetachFromPanelEvent>(evt=>{
                if(evt.target!=page)return;
                if(saveSlotsPage==page)saveSlotsPage=null;
                ReleaseSavedMapPreview();
            });
            VisualElement content=page;
            if(saving)
            {
                childMenu=page;
                modal.style.display=DisplayStyle.None;
                page.style.backgroundColor=new Color(.025f,.055f,.07f,.62f);
                page.style.alignItems=Align.Center;
                page.style.justifyContent=Justify.Center;
                content=LobbyPanel();
                content.style.width=Length.Percent(100);
                content.style.maxWidth=900;
                content.style.height=Length.Percent(82);
                page.Add(content);
            }

            else
            {
                content = new VisualElement();
                content.AddToClassList("load-library");
                page.Add(content);
            }

            void Back()
            {
                if(saveSlotBusy)return;
                CloseMatchSlots(page,saving);
            }

            var title = LobbyText(saving ? "Сохранить матч" : "Загрузка", saving ? 28 : 42);
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            content.Add(title);

            var columns=ReplayRow();
            columns.style.alignItems=Align.Stretch;
            columns.style.flexGrow=1;
            columns.style.minHeight=0;
            content.Add(columns);
            var list=saving?new VisualElement():LobbyPanel();
            list.style.flexGrow=3;
            list.style.flexBasis=0;
            list.style.minHeight=0;
            columns.Add(list);
            VisualElement details=null;
            if(!saving)
            {
                columns.style.flexDirection = FlexDirection.Column;
                details = LobbyPanel();
                details.AddToClassList("load-library-details");
                columns.Add(details);
                list.Add(LobbyText("Сохранения матчей",18,LobbyCyan));
            }

            var tableHead=ReplayRow();
            tableHead.AddToClassList("match-menu-header");
            AddSaveColumns(tableHead,"Карта","Игроки","Время матча","Сохранено",Muted);
            list.Add(tableHead);
            var rows=new ScrollView(ScrollViewMode.Vertical);
            rows.style.flexGrow=1;
            list.Add(rows);

            var status=LobbyText("",14,Amber);
            status.name="match-slot-status";
            status.style.whiteSpace=WhiteSpace.Normal;
            status.style.display=DisplayStyle.None;
            content.Add(status);
            void ShowStatus(string message)
            {
                status.text=message;
                status.style.display=string.IsNullOrEmpty(message)?DisplayStyle.None:DisplayStyle.Flex;
            }

            var actions=MatchMenuActions();
            content.Add(actions);
            if(saving)
            {
                var back=MatchCancel(Back,"save-match-back");
                SizeSaveAction(back,112);
                actions.Add(back);
            }
            else
            {
                actions.style.justifyContent = Justify.SpaceBetween;
                actions.Add(MatchBack("Главное меню", "load-match-back", Back, withIcon: true));
            }
            LocalMatchSaveLibrary.Slot selected=null;
            Button activeRow=null;
            Button apply=null;

            void Confirm()
            {
                if(saveSlotBusy||apply?.enabledInHierarchy!=true)return;
                if(!saving)
                {
                    BeginLoadSavedMatch(selected,ShowStatus);
                    return;
                }
                if(!CanSaveLocalMatch||!menuPaused){ShowStatus("Сейчас матч сохранить нельзя.");return;}
                if(selected==null)BeginSaveMatch(null,page,apply,ShowStatus);
                else ConfirmSaveOverwrite(page,activeRow,()=>BeginSaveMatch(selected.Id,page,apply,ShowStatus));
            }

            apply=OrbitalTheme.Action(saving?"Сохранить":"Загрузить матч",Confirm,
                saving?"save-match-confirm":"load-match-confirm",true);
            SizeSaveAction(apply,saving?162:216);
            new NativeControllerGlyph("A",()=>MenuPad,false).AttachToButton(apply);
            actions.Add(apply);

            void Select(Button row,LocalMatchSaveLibrary.Slot slot)
            {
                if(saveSlotBusy||activeRow==row)return;
                activeRow?.RemoveFromClassList("match-menu-selected");
                activeRow=row;
                selected=slot;
                row.AddToClassList("match-menu-selected");
                apply.SetEnabled(saving||slot?.CanLoad==true);
                ShowStatus("");
                if(!saving)FillSavedMatchDetails(details,slot);
            }

            Button AddRow(LocalMatchSaveLibrary.Slot slot)
            {
                var row=new Button{ name=slot==null?"save-match-new":"match-slot-"+slot.Id.ToString("N") };
                row.AddToClassList("match-menu-row");
                row.clicked+=()=>Select(row,slot);
                row.RegisterCallback<FocusInEvent>(_=>Select(row,slot));
                row.RegisterCallback<NavigationSubmitEvent>(evt=>{
                    Select(row,slot);
                    Confirm();
                    evt.StopImmediatePropagation();
                },TrickleDown.TrickleDown);
                var h=slot?.Metadata;
                if(slot==null)row.Add(ReplayCell("＋  Новый слот",100,LobbyCyan));
                else if(h==null)row.Add(LobbyText("Повреждённое сохранение",16,Muted));
                else AddSaveColumns(row,h.MapName,h.Lobby.Participants.Count.ToString(),
                    ReplayTime(PlayableRuntime.MatchSecondsAt(h.Tick)),
                    new DateTime(h.SavedUtcTicks,DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm"),Ink);
                rows.Add(row);
                return row;
            }

            Button initial=saving?AddRow(null):null;
            LocalMatchSaveLibrary.Slot initialSlot=null;
            try
            {
                foreach(var slot in LocalSaves.List())
                {
                    var row=AddRow(slot);
                    if(initial==null){initial=row;initialSlot=slot;}
                }
            }
            catch(Exception error) when(IsSaveIoError(error))
            {
                ShowStatus("Не удалось открыть список сохранений.");
                Debug.LogWarning("Сохранения: "+error.Message);
            }

            if(initial!=null)
                Select(initial,initialSlot);
            else
            {
                apply.SetEnabled(false);
                details?.Add(LobbyText("Сохранений пока нет.",14,Muted));
            }
            menuNavigation.Start=null;
            menuNavigation.SetScope(page,Back,initial??page.Q<Button>("load-match-back"));
        }

        private void AddSaveColumns(VisualElement row,string map,string players,string elapsed,string saved,Color color)
        {
            row.Add(ReplayCell(map,36,color));
            row.Add(ReplayCell(players,14,color));
            row.Add(ReplayCell(elapsed,21,color));
            row.Add(ReplayCell(saved,29,color));
        }

        private void FillSavedMatchDetails(VisualElement details,LocalMatchSaveLibrary.Slot slot)
        {
            details.Clear();
            ReleaseSavedMapPreview();
            var h=slot?.Metadata;
            if(h==null)
            {
                details.Add(LobbyText("Не удалось прочитать сохранение.",14,Muted));
                return;
            }
            var info = new VisualElement();
            info.AddToClassList("load-library-metadata");
            info.Add(LobbyText(h.MapName, 22));
            try
            {
                var map=CreateLobbyTerrain(h.Lobby,h.MapRevision);
                var previewProfile=PlayableProfile.Create(h.Profile,map,h.ProfileLabel);
                if(h.Lobby.ThermalRift)
                    previewProfile=WithRiftYards(previewProfile,RiftLobbyYards(h.Lobby,h.Lobby.ExplicitSeed));
                savedMapTexture=PlayableTacticalMapTerrain.LoadPackagedTexture(previewProfile);
                var preview=new PlayableMapSurface(previewProfile,savedMapTexture);
                SetLobbyMapMarks(preview,previewProfile);
                var frame=LobbyPreviewFrame(preview);
                frame.AddToClassList("load-library-map");
                frame.style.maxHeight = 208;
                frame.style.marginTop = frame.style.marginBottom = 0;
                details.Add(frame);
            }
            catch(Exception error) when(IsSaveIoError(error)||error is InvalidOperationException)
            {
                details.Add(LobbyText("Миникарта недоступна.",14,Muted));
            }
            details.Add(info);
            var bots=h.Lobby.Participants.Count-1;
            var botLabel=bots==1?"бот":bots is >=2 and <=4?"бота":"ботов";
            AddSavedMatchDetail(info,"Игроки",$"1 человек, {bots} {botLabel}");
            AddSavedMatchDetail(info,"Время матча",ReplayTime(PlayableRuntime.MatchSecondsAt(h.Tick)));
            AddSavedMatchDetail(info,"Сохранено",new DateTime(h.SavedUtcTicks,DateTimeKind.Utc)
                .ToLocalTime().ToString("dd.MM.yyyy 'в' HH:mm"));
            if(!slot.CanLoad)info.Add(LobbyText("Формат сохранения несовместим.",14,Muted));
        }

        private void AddSavedMatchDetail(VisualElement details,string label,string value)
        {
            var row=ReplayRow();
            row.style.justifyContent=Justify.SpaceBetween;
            row.Add(LobbyText(label,14,Muted));
            row.Add(LobbyText(value,14));
            details.Add(row);
        }

        private void ReleaseSavedMapPreview()
        {
            if(savedMapTexture)Destroy(savedMapTexture);
            savedMapTexture=null;
        }

        private void CloseMatchSlots(VisualElement page,bool saving)
        {
            if(childMenu==page)childMenu=null;
            page.RemoveFromHierarchy();
            if(saving)
            {
                modalWasVisible=false;
                modal.style.display=DisplayStyle.Flex;
                SyncModalFocus();
                menuNavigation.Focus(pauseSaveMatch);
            }
            else if(nativeMainMenu?.ScreenRoot!=null)
                nativeMainMenu.RestoreFocus(nativeMainMenu.ScreenRoot.Q<Button>("main-load-match"));
            else
            {
                menuScreen.style.display=DisplayStyle.Flex;
                menuNavigation.SetScope(menuScreen,null,menuScreen.Q<Button>("main-load-match"));
            }
        }

        private void ConfirmSaveOverwrite(VisualElement page,Button invoker,Action commit)
        {
            var curtain=MatchMenuDialog(page,"Перезаписать выбранное сохранение?",out var card);
            void Cancel()
            {
                curtain.RemoveFromHierarchy();
                menuNavigation.SetScope(page,()=>CloseMatchSlots(page,true),invoker);
            }
            var actions=MatchMenuActions();
            var back=MatchCancel(Cancel,"save-overwrite-cancel");
            var apply=OrbitalTheme.Action("Перезаписать",()=>{Cancel();commit();},"save-overwrite-confirm",true);
            SizeSaveAction(back,112);
            SizeSaveAction(apply,180);
            new NativeControllerGlyph("A",()=>MenuPad,false).AttachToButton(apply);
            actions.Add(back);
            actions.Add(apply);
            card.Add(actions);
            menuNavigation.SetScope(curtain,Cancel,back);
        }

        private static void SizeSaveAction(Button button,float width)
        {
            button.style.minWidth=width;
            button.style.flexShrink=0;
            button.style.whiteSpace=WhiteSpace.NoWrap;
        }

        private void BeginSaveMatch(Guid? slot,VisualElement page,Button apply,Action<string> status)
        {
            if(saveSlotBusy||!CanSaveLocalMatch||!menuPaused)return;
            var match=runtime;
            var lobby=match.LobbyConfiguration;
            lobby.HasExplicitSeed=true;
            lobby.ExplicitSeed=match.MatchSeed;
            foreach(var participant in lobby.Participants)participant.DeviceId=0;
            var terrain=profile.AuthoredMap;
            var header=new LocalMatchSaveLibrary.Header
            {
                Lobby=lobby,MapId=terrain.Id,MapName=ReplayMapName(lobby),
                MapRevision=terrain.Revision.ToString(CultureInfo.InvariantCulture),
                Profile=profile.CopyData(),ProfileLabel=profile.DisplayName,Ai=match.NativeAiProfile.CopyData()
            };
            saveSlotBusy=true;
            apply.SetEnabled(false);
            status("Сохранение…");
            var write=SaveSlotAsync(match,LocalSaves,slot,header,Application.temporaryCachePath);
            StartCoroutine(FinishSaveMatch(write,page,apply,status));
        }

        private static async Task SaveSlotAsync(PlayableRuntime match,LocalMatchSaveLibrary library,Guid? slot,
            LocalMatchSaveLibrary.Header header,string spoolDirectory)
        {
            var bytes=await match.RequestCaptureBytes().ConfigureAwait(false);
            using var prefix=ReplayFiles.Spool(spoolDirectory);
            await match.RequestReplayPrefix(prefix).ConfigureAwait(false);
            library.Save(slot,header,bytes,prefix);
        }

        private IEnumerator FinishSaveMatch(Task write,VisualElement page,Button apply,Action<string> status)
        {
            while(!write.IsCompleted)yield return null;
            saveSlotBusy=false;
            if(page.panel==null)yield break;
            apply.SetEnabled(true);
            if(write.Status==TaskStatus.RanToCompletion)
            {
                // Refresh the list so a second save can also target the new slot.
                childMenu=null;
                page.RemoveFromHierarchy();
                ShowMatchSlots(saving:true);
                var message=saveSlotsPage.Q<Label>("match-slot-status");
                message.text="Матч сохранён.";
                message.style.display=DisplayStyle.Flex;
            }
            else
            {
                Debug.LogWarning("Сохранение: "+(write.Exception?.GetBaseException().Message??"операция отменена"));
                status("Не удалось сохранить матч. Попробуйте ещё раз.");
            }
        }

        private void BeginLoadSavedMatch(LocalMatchSaveLibrary.Slot slot,Action<string> status)
        {
            if(saveSlotBusy||slot?.CanLoad!=true||!inLobby||preparing)return;
            var pad=menuNavigation.UsingGamepad?MenuPad:null;
            saveSlotBusy=true;
            status("Чтение сохранения…");
            var library=LocalSaves;
            string spoolDirectory=Application.temporaryCachePath;
            StartCoroutine(OpenSavedMatch(Task.Run(()=>library.Load(slot.Id,spoolDirectory)),pad?.deviceId??0,status));
        }

        private IEnumerator OpenSavedMatch(Task<LocalMatchSaveLibrary.LoadedSave> read,
            int deviceId,Action<string> status)
        {
            while(!read.IsCompleted)yield return null;
            saveSlotBusy=false;
            if(read.Status!=TaskStatus.RanToCompletion)
            {
                Debug.LogWarning("Загрузка: "+(read.Exception?.GetBaseException().Message??"операция отменена"));
                status("Не удалось загрузить сохранение.");
                yield break;
            }

            using var saved=read.Result;
            matchSetup=saved.Metadata.Lobby;
            matchSetup.Participants.Single(p=>p.Human).DeviceId=deviceId;
            saveSlotsPage.RemoveFromHierarchy();
            menuNavigation.SetScope(null);
            preparing=preparingPresentation=true;
            cameraView.enabled=false;
            loadingScreen.Q<Label>("loading-profile").style.display=DisplayStyle.None;
            OrbitalLoadingView.SetTitle(loadingScreen, saved.Metadata.MapName);
            loadingScreen.Q<Label>("loading-status").text="Загрузка матча…";
            panelRoot.Add(loadingScreen);
            loadingScreen.style.display=DisplayStyle.Flex;
            yield return LoadingPreparation.Run(PrepareLobbyMatch(saved),FailSavedMatch);
        }

        private void FailSavedMatch(Exception error)
        {
            Debug.LogWarning("Загрузка: "+error.Message);
            runtime?.RequestStop();
            runtime=null;
            matchSetup=null;
            preparing=preparingPresentation=false;
            DisposeLocalChildren();
            ResetLocalViewport();
            loadingScreen.style.display=DisplayStyle.None;
            ShowMainMenu();
            ShowLoadMatchSlots();
            var message=saveSlotsPage.Q<Label>("match-slot-status");
            message.text="Сохранение не удалось восстановить.";
            message.style.display=DisplayStyle.Flex;
        }

        private static bool IsSaveIoError(Exception error)=>error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException;
    }
}
