using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // Shared approved artwork; layout and progress remain procedural.
    public sealed class OrbitalGlyph : VisualElement
    {
        static readonly System.Collections.Generic.Dictionary<string, Texture2D> Textures = new();
        readonly Image artwork;
        readonly ModelPortrait portrait;
        readonly ResearchIcon emblem;
        readonly VisualElement progressOverlay;
        string kind;
        bool squarePortrait, researchUpgrade;
        Color tint = OrbitalTheme.Ink;
        readonly RadialCardProfile profile=RadialCardProfile.Load();
        public static bool IsUtilityArtwork(string key)=>key=="repair"||key=="sale"||key=="rally";
        public string Kind { get => kind; set => SetArtwork(value,squarePortrait); }
        internal void SetArtwork(string key,bool fitSquarePortrait,bool markResearchUpgrade=false,bool compact=false)
        {
            if(kind==key&&squarePortrait==fitSquarePortrait&&researchUpgrade==markResearchUpgrade)return;
            kind=key;squarePortrait=fitSquarePortrait;researchUpgrade=markResearchUpgrade;
            UpdateArtwork();
        }
        public Color Tint { get => tint; set { tint=value;float brightness=IsUtilityArtwork(kind)?profile.utilityIconBrightness:1;artwork.tintColor=new Color(value.r/OrbitalTheme.Ink.r*brightness,value.g/OrbitalTheme.Ink.g*brightness,value.b/OrbitalTheme.Ink.b*brightness,value.a);portrait.SetOutlineColor(value==OrbitalTheme.Ink?new Color(.60f,.72f,.77f,.65f):value);emblem.Set(kind,tint!=OrbitalTheme.Muted); } }
        double progress=-1;
        public double Progress { get => progress; set { progress=value;progressOverlay.MarkDirtyRepaint(); } }
        public static Texture2D TextureFor(string kind)
        {
            var portrait=DockArtwork.TextureFor(kind);if(portrait!=null)return portrait;
            string asset=kind switch { "reinforced-concrete-2" => "reinforced-concrete", "credits" or "income" => "dollar", "science" => "scientific-center", "building" => "headquarters", _ => kind };
            if(string.IsNullOrEmpty(asset))return null;
            if(!Textures.TryGetValue(asset,out var texture)){
                texture=Resources.Load<Texture2D>("OrbitalIcons/"+asset);
                if(texture!=null)Textures.Add(asset,texture);
            }
            return texture;
        }
        public OrbitalGlyph(string kind,bool fitSquarePortrait=false)
        {
            pickingMode=PickingMode.Ignore;style.width=32;style.height=26;
            artwork=new Image {name="glyph-artwork",pickingMode=PickingMode.Ignore,scaleMode=ScaleMode.ScaleToFit};
            artwork.style.position=Position.Absolute;artwork.style.left=0;artwork.style.right=0;artwork.style.top=0;artwork.style.bottom=0;
            Add(artwork);
            portrait=new ModelPortrait("glyph-portrait"){name="glyph-model"};
            emblem=new ResearchIcon{name="glyph-emblem",pickingMode=PickingMode.Ignore};
            foreach(var layer in new VisualElement[]{portrait,emblem}){layer.style.position=Position.Absolute;layer.style.left=layer.style.right=layer.style.top=layer.style.bottom=0;Add(layer);}

            // Paint after the texture so opaque silhouette pixels cannot hide the existing arc.
            progressOverlay=new VisualElement {name="glyph-progress",pickingMode=PickingMode.Ignore};
            progressOverlay.style.position=Position.Absolute;progressOverlay.style.left=0;progressOverlay.style.right=0;progressOverlay.style.top=0;progressOverlay.style.bottom=0;
            progressOverlay.generateVisualContent+=Draw;Add(progressOverlay);
            SetArtwork(kind,fitSquarePortrait);Tint=OrbitalTheme.Ink;
        }
        void UpdateArtwork()
        {
            bool isEmblem=ResearchEmblem.Supports(kind);portrait.Set(isEmblem?null:kind,fitContent:!squarePortrait&&kind=="leviathan",researchUpgrade:researchUpgrade&&!isEmblem);
            if(squarePortrait)portrait.FitSquareContent(0);
            bool model=portrait.Texture!=null;
            portrait.style.display=model?DisplayStyle.Flex:DisplayStyle.None;
            emblem.style.display=isEmblem?DisplayStyle.Flex:DisplayStyle.None;
            artwork.image=model||isEmblem?null:TextureFor(kind);
            artwork.style.display=model||isEmblem?DisplayStyle.None:DisplayStyle.Flex;
            Tint=tint;emblem.Set(kind,tint!=OrbitalTheme.Muted);
        }
        internal void FitEventContent(float inset)
        {
            if (portrait.Texture!=null)
            {
                portrait.FilterOutlineForResults();
                portrait.FitSquareContent(inset);
            }
            else if (artwork.image!=null) SetFallbackFrame(PortraitFraming.SquareUvFor(kind));
        }
        internal void SetFallbackFrame(Rect uv) => artwork.uv=uv;
        public void Set(string kind,Color tint,double progress=-1,bool markResearchUpgrade=false,bool compact=false){SetArtwork(kind,squarePortrait,markResearchUpgrade);Tint=tint;Progress=progress;MarkDirtyRepaint();}
        void Draw(MeshGenerationContext ctx)
        {
            float w=contentRect.width,h=contentRect.height;
            if(w<=0||h<=0)return;
            if(Progress<0)return;
            var p=ctx.painter2D;p.strokeColor=OrbitalTheme.Cyan;p.lineWidth=3;p.BeginPath();
            p.Arc(new Vector2(w/2,h/2),Mathf.Min(w,h)*.47f,-90,-90+(float)Math.Min(1,Progress)*360);p.Stroke();
        }
    }

    public static class OrbitalPrecision
    {
        static RadialCardProfile queueProfile;
        public static string BuildingGlyph(Spacewars.Simulation.PlayableBuildingKind kind)=>kind switch {
            Spacewars.Simulation.PlayableBuildingKind.GaussTower=>"gauss-tower",
            Spacewars.Simulation.PlayableBuildingKind.RepairTower=>"repair-tower",
            Spacewars.Simulation.PlayableBuildingKind.SentryTurret=>"sentry-turret",
            Spacewars.Simulation.PlayableBuildingKind.Headquarters=>"headquarters",
            Spacewars.Simulation.PlayableBuildingKind.Outpost=>"outpost",
            Spacewars.Simulation.PlayableBuildingKind.RelayTower=>"relay-tower",
            Spacewars.Simulation.PlayableBuildingKind.Mine=>"mine",
            Spacewars.Simulation.PlayableBuildingKind.Hangar=>"hangar",
            Spacewars.Simulation.PlayableBuildingKind.ExperimentalWorkshop=>"experimentalWorkshop",
            Spacewars.Simulation.PlayableBuildingKind.Factory=>"factory",
            Spacewars.Simulation.PlayableBuildingKind.Refinery=>"refinery",
            Spacewars.Simulation.PlayableBuildingKind.ScientificCenter=>"science",
            _=>"building"
        };
        public static string BuildingArtwork(Spacewars.Simulation.PlayableBuildingKind kind,bool upgraded=false)=>upgraded?kind switch {
            Spacewars.Simulation.PlayableBuildingKind.Factory=>"factoryUpgraded",
            Spacewars.Simulation.PlayableBuildingKind.Hangar=>"hangarUpgraded",
            Spacewars.Simulation.PlayableBuildingKind.Refinery=>"refineryUpgraded",
            Spacewars.Simulation.PlayableBuildingKind.ScientificCenter=>"scientificCenterUpgraded",
            _=>BuildingGlyph(kind)
        }:BuildingGlyph(kind);
        public static string BuildingArtwork(Spacewars.Simulation.PlayableBuildingSnapshot building)=>BuildingArtwork(building.Kind,building.ModelUpgraded);
        public static string ResearchGlyph(Spacewars.Simulation.PlayableResearchKind kind)=>kind switch {
            Spacewars.Simulation.PlayableResearchKind.TankChassis=>"vepr-chassis",
            Spacewars.Simulation.PlayableResearchKind.TankHull=>"vepr-hull",
            Spacewars.Simulation.PlayableResearchKind.IglaPiercing=>"igla-piercing",
            Spacewars.Simulation.PlayableResearchKind.HawkWarheads=>"hawk-warheads",
            Spacewars.Simulation.PlayableResearchKind.ExplorerAssaultGuns=>"assault",
            Spacewars.Simulation.PlayableResearchKind.ShkvalGuidance=>"guidance",
            Spacewars.Simulation.PlayableResearchKind.ReinforcedConcrete=>"reinforced-concrete",
            Spacewars.Simulation.PlayableResearchKind.AdvancedReinforcedConcrete=>"reinforced-concrete-2",
            Spacewars.Simulation.PlayableResearchKind.ExplorerRocketLauncher=>ModelPortrait.RocketLauncherArtwork,
            Spacewars.Simulation.PlayableResearchKind.HawkSalvoSystems=>"hawk-salvo-research",
            Spacewars.Simulation.PlayableResearchKind.ImprovedWeaponSystems=>"weapon-systems-1",
            Spacewars.Simulation.PlayableResearchKind.AdvancedWeaponSystems=>"weapon-systems-2",
            Spacewars.Simulation.PlayableResearchKind.ImprovedDefensiveSystems=>"defensive-systems-1",
            Spacewars.Simulation.PlayableResearchKind.AdvancedDefensiveSystems=>"defensive-systems-2",
            Spacewars.Simulation.PlayableResearchKind.UltimateWeaponSystems=>"weapon-systems-3",
            Spacewars.Simulation.PlayableResearchKind.UltimateDefensiveSystems=>"defensive-systems-3",
            Spacewars.Simulation.PlayableResearchKind.ScientificCenterUpgrade=>"scientificCenterUpgraded",
            _=>"science"
        };
        public static string Glyph(string id)
        {
            if(string.IsNullOrEmpty(id))return "building";
            var suffix=id.Substring(id.LastIndexOf(':')+1);
            if(id.StartsWith("build:",StringComparison.Ordinal)&&Enum.TryParse<Spacewars.Simulation.PlayableBuildingKind>(suffix,out var building))return BuildingGlyph(building);
            return suffix switch {
                "rally"=>"rally", "sale"=>"sale", "repair"=>"repair", "upgrade"=>"upgrade", "producer-upgrade"=>"upgrade",
                "igla"=>"igla", "tank"=>"tank", "explorer"=>"explorer", "shkval"=>"shkval", "hawk"=>"hawk",
                "tank-chassis"=>"vepr-chassis", "TankHull"=>"vepr-hull", "IglaPiercing"=>"igla-piercing", "HawkWarheads"=>"hawk-warheads", "explorer-assault-guns"=>"assault", "shkval-guidance"=>"guidance", "ExplorerRocketLauncher"=>ModelPortrait.RocketLauncherArtwork, "HawkSalvoSystems"=>"hawk-salvo-research", "ReinforcedConcrete"=>"reinforced-concrete", "AdvancedReinforcedConcrete"=>"reinforced-concrete-2",
                "UltimateWeaponSystems"=>"weapon-systems-3", "UltimateDefensiveSystems"=>"defensive-systems-3", "ScientificCenterUpgrade"=>"scientificCenterUpgraded",
                "ImprovedWeaponSystems"=>"weapon-systems-1", "AdvancedWeaponSystems"=>"weapon-systems-2",
                "ImprovedDefensiveSystems"=>"defensive-systems-1", "AdvancedDefensiveSystems"=>"defensive-systems-2",
                _=>"building"
            };
        }
        public static void Frame(VisualElement element,Color? outline=null,bool flush=false)
        {
            element.style.backgroundColor=Color.clear;
            element.style.borderTopWidth=element.style.borderBottomWidth=element.style.borderLeftWidth=element.style.borderRightWidth=0;
            element.generateVisualContent+=ctx=>{
                float w=element.contentRect.width+element.resolvedStyle.paddingLeft+element.resolvedStyle.paddingRight;
                float h=element.contentRect.height+element.resolvedStyle.paddingTop+element.resolvedStyle.paddingBottom;
                if(w<=0||h<=0)return;var p=ctx.painter2D;p.fillColor=OrbitalTheme.Panel;p.strokeColor=outline??OrbitalTheme.Line;p.lineWidth=1;
                p.BeginPath();
                if(flush){p.MoveTo(Vector2.zero);p.LineTo(new Vector2(w,0));p.LineTo(new Vector2(w,h));p.LineTo(new Vector2(0,h));}
                else{p.MoveTo(new Vector2(9,0));p.LineTo(new Vector2(w-9,0));p.LineTo(new Vector2(w,9));p.LineTo(new Vector2(w,h-9));p.LineTo(new Vector2(w-9,h));p.LineTo(new Vector2(9,h));p.LineTo(new Vector2(0,h-9));p.LineTo(new Vector2(0,9));}
                p.ClosePath();p.Fill();p.Stroke();
                p.strokeColor=outline??OrbitalTheme.Cyan;p.BeginPath();p.MoveTo(new Vector2(flush?0:9,0));p.LineTo(new Vector2(Mathf.Min(w-9,58),0));p.Stroke();
            };
        }
        public static void QueueCard(Button button,string glyph,double progress,bool filled,bool repeat=false,string title=null,string status=null,bool markResearchUpgrade=false,bool compact=false)
        {
            bool current=filled&&progress>=0;
            bool active=current&&!compact;
            button.AddToClassList("dock-order");button.EnableInClassList("dock-spare",!filled);
            var p=queueProfile??=RadialCardProfile.Load();
            const float titleTop=2,titleHeight=14,statusHeight=14;
            const float railBottom=4,railHeight=3,railGap=2,borderWidth=1;
            const float statusTop=titleTop+titleHeight,contentBottom=railBottom+railHeight+railGap;
            float iconSize=compact?28:p.dockOrderHeight;
            float width=active?p.dockActiveWidth:iconSize;
            // Reserve a full-height portrait or the two text lines, then place the rail below both.
            float contentHeight=Mathf.Max(iconSize,statusTop+statusHeight);
            float height=active?contentHeight+contentBottom+2*borderWidth:iconSize;
            button.style.width=width;button.style.minWidth=width;button.style.maxWidth=width;
            button.style.height=height;button.style.minHeight=height;button.style.maxHeight=height;
            button.style.alignSelf=Align.Center;button.style.flexGrow=0;button.style.flexShrink=0;button.style.flexBasis=StyleKeyword.Auto;
            button.style.color=Color.clear;button.style.fontSize=active?11:9;button.style.unityTextAlign=active?TextAnchor.MiddleRight:TextAnchor.LowerCenter;
            button.style.paddingBottom=filled?5:0;button.style.paddingTop=active?14:0;
            button.style.paddingLeft=active?36:1;button.style.paddingRight=active?8:1;
            button.style.marginLeft=0;button.style.marginRight=compact?2:4;button.style.marginTop=button.style.marginBottom=0;
            button.style.backgroundColor=active?new Color(.14f,.27f,.31f,.55f):new Color(.2f,.3f,.35f,filled?.10f:0);
            button.style.borderTopLeftRadius=button.style.borderTopRightRadius=button.style.borderBottomLeftRadius=button.style.borderBottomRightRadius=3;
            var edge=current?new Color(.4f,.78f,.85f,.45f):new Color(.5f,.65f,.7f,filled?.16f:.10f);
            button.style.borderTopColor=button.style.borderBottomColor=button.style.borderLeftColor=button.style.borderRightColor=edge;
            button.style.borderTopWidth=button.style.borderBottomWidth=button.style.borderLeftWidth=button.style.borderRightWidth=borderWidth;
            var icon=button.Q<OrbitalGlyph>();if(icon==null){icon=new OrbitalGlyph(glyph);icon.style.position=Position.Absolute;button.Add(icon);}
            var portrait=button.Q<ModelPortrait>("order-artwork");if(portrait==null){portrait=new ModelPortrait("order-portrait"){name="order-artwork"};portrait.style.position=Position.Absolute;button.Add(portrait);}
            portrait.Set(filled?glyph:null,researchUpgrade:filled&&markResearchUpgrade);var texture=portrait.Texture;
            portrait.style.display=texture!=null?DisplayStyle.Flex:DisplayStyle.None;
            icon.style.display=filled&&texture==null?DisplayStyle.Flex:DisplayStyle.None;icon.Set(glyph,OrbitalTheme.Ink,progress);icon.Q("glyph-progress").style.display=DisplayStyle.None;
            foreach(var art in new VisualElement[]{icon,portrait})
            {
                float size=iconSize;
                art.style.left=active?new StyleLength(0f):new StyleLength(Length.Percent(50));
                art.style.marginLeft=active?0:-size/2;art.style.top=0;art.style.width=size;art.style.height=size;
            }
            var titleRow=button.Q("order-title-row");if(titleRow==null){titleRow=new VisualElement{name="order-title-row",pickingMode=PickingMode.Ignore};titleRow.style.position=Position.Absolute;titleRow.style.flexDirection=FlexDirection.Row;titleRow.style.alignItems=Align.Center;titleRow.style.height=18;button.Add(titleRow);}
            titleRow.style.left=active?iconSize:4;titleRow.style.right=4;titleRow.style.top=active?titleTop:iconSize-18;titleRow.style.height=active?titleHeight:18;titleRow.style.display=active?DisplayStyle.Flex:DisplayStyle.None;
            var caption=button.Q<Label>("order-name");if(caption==null){caption=new Label{name="order-name",pickingMode=PickingMode.Ignore};caption.style.flexShrink=1;caption.style.flexGrow=0;caption.style.minWidth=0;caption.style.marginLeft=caption.style.marginRight=caption.style.marginTop=caption.style.marginBottom=0;caption.style.paddingLeft=caption.style.paddingRight=0;caption.style.unityTextAlign=TextAnchor.MiddleLeft;caption.style.fontSize=10;caption.style.color=OrbitalTheme.Ink;caption.style.whiteSpace=WhiteSpace.NoWrap;caption.style.overflow=Overflow.Hidden;caption.style.textOverflow=TextOverflow.Ellipsis;titleRow.Add(caption);}
            caption.text=title??glyph;
            var state=button.Q<Label>("order-status");if(state==null){state=new Label{name="order-status",pickingMode=PickingMode.Ignore};state.style.position=Position.Absolute;state.style.whiteSpace=WhiteSpace.NoWrap;button.Add(state);}
            state.text=active?status??button.text:filled?"":"·";state.style.display=filled&&!active?DisplayStyle.None:DisplayStyle.Flex;state.style.color=active?OrbitalTheme.Ink:OrbitalTheme.Muted;
            state.style.fontSize=active?11:9;state.style.unityTextAlign=active?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter;
            state.style.marginLeft=state.style.marginRight=state.style.marginTop=state.style.marginBottom=0;
            state.style.paddingLeft=state.style.paddingRight=state.style.paddingTop=state.style.paddingBottom=0;
            state.style.left=active?iconSize:0;state.style.right=4;state.style.top=active?statusTop:5;
            state.style.bottom=active?new StyleLength(contentBottom):new StyleLength(StyleKeyword.Auto);
            var rail=button.Q("order-progress-rail");if(rail==null){rail=new VisualElement{name="order-progress-rail",pickingMode=PickingMode.Ignore};rail.style.position=Position.Absolute;rail.style.left=8;rail.style.right=8;rail.style.bottom=railBottom;rail.style.overflow=Overflow.Hidden;rail.style.borderTopLeftRadius=rail.style.borderTopRightRadius=rail.style.borderBottomLeftRadius=rail.style.borderBottomRightRadius=2;rail.style.height=railHeight;rail.style.backgroundColor=OrbitalTheme.Line;var fill=new VisualElement{name="order-progress",pickingMode=PickingMode.Ignore};fill.style.height=railHeight;fill.style.backgroundColor=OrbitalTheme.Cyan;rail.Add(fill);button.Add(rail);}
            rail.style.display=active?DisplayStyle.Flex:DisplayStyle.None;rail[0].style.width=Length.Percent((float)(Math.Max(0,Math.Min(1,progress))*100));
            var badge=button.Q<Label>("repeat-badge");
            if(badge==null)
            {
                badge=new Label("∞"){name="repeat-badge",pickingMode=PickingMode.Ignore};
                badge.style.position=Position.Absolute;
                badge.style.marginLeft=badge.style.marginRight=badge.style.marginTop=badge.style.marginBottom=0;
                badge.style.paddingLeft=badge.style.paddingRight=badge.style.paddingTop=badge.style.paddingBottom=0;
                badge.style.unityTextAlign=TextAnchor.MiddleCenter;
                badge.style.color=OrbitalTheme.Cyan;
                badge.style.unityTextOutlineColor=Color.black;
                badge.style.unityTextOutlineWidth=.75f;
                button.Add(badge);
            }
            badge.style.left=icon.style.left;
            badge.style.marginLeft=icon.style.marginLeft;
            badge.style.top=icon.style.top;
            badge.style.width=badge.style.height=iconSize;
            badge.style.fontSize=iconSize*.55f;
            badge.style.display=repeat?DisplayStyle.Flex:DisplayStyle.None;

        }
    }
}
