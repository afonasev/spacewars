using System;
using Spacewars.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public static class NativeControlsHelp
    {
        internal const string ClassicTitle = "Классическая";
        internal const string AlternativeTitle = "Альтернативная";
        private static readonly string[] Titles = { "Поле", "Здания", "Группы", "Карта", "Клавиатура и мышь" };
        private static readonly string[] Images = { "field-events-up", "buildings", "groups", "map", "keyboard" };

        public static VisualElement Open(VisualElement root, NativeMenuNavigation navigation, Action closed,bool inMatch=false)
        {
            var page = OrbitalTheme.Screen(root, "controls-help");
            page.AddToClassList(inMatch?"controls-help-in-match":"controls-help-command-post");
            if(!inMatch)CommandPostBackdrop.Apply(page,.24f);
            var card = OrbitalTheme.Card(page);
            card.style.width = 1200;
            card.style.maxWidth = Length.Percent(96);
            card.style.maxHeight = Length.Percent(94);
            card.style.height = Length.Percent(94);
            card.style.paddingTop = card.style.paddingBottom = 12;
            card.style.paddingLeft = card.style.paddingRight = 16;
            card.style.minHeight = 0;
            var title = OrbitalTheme.Text("УПРАВЛЕНИЕ", "orbital-title");
            title.style.fontSize = 22;
            title.style.marginBottom = 8;
            card.Add(title);

            var tabs = new VisualElement();
            tabs.style.flexDirection = FlexDirection.Row;
            tabs.style.flexWrap = Wrap.Wrap;
            card.Add(tabs);

            var layouts = new VisualElement { name = "help-keyboard-layouts" };
            layouts.style.flexDirection = FlexDirection.Row;
            layouts.style.flexWrap = Wrap.Wrap;
            card.Add(layouts);

            var scroll = OrbitalTheme.Scroll(ScrollViewMode.Vertical);
            scroll.name = "controls-scroll";
            scroll.focusable = true;
            scroll.style.flexGrow = 1;
            scroll.style.flexShrink = 1;
            scroll.style.minHeight = 0;
            card.Add(scroll);

            var classicRotation = OrbitalTheme.Text("СКМ + движение мыши влево или вправо — поворот камеры", "orbital-muted");
            scroll.Add(classicRotation);
            var classicBaseCycle = OrbitalTheme.Text("R — следующая база", "orbital-muted");
            scroll.Add(classicBaseCycle);

            var image = new Image { name = "controls-help-image", scaleMode = ScaleMode.ScaleToFit };
            image.style.width = Length.Percent(100);
            image.style.flexShrink = 0;
            image.style.marginTop = 8;
            scroll.Add(image);
            scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                float width=evt.newRect.width;var asset=image.image;
                if(width>0&&asset!=null)image.style.height=Mathf.Max(220,width*asset.height/asset.width,scroll.contentViewport.resolvedStyle.height);
            });

            var alternativeSheet = BuildAlternativeKeyboardSheet();
            scroll.Add(alternativeSheet);


            var equivalents = OrbitalTheme.Text("", "orbital-muted");
            equivalents.name = "help-controller-equivalents";
            equivalents.style.whiteSpace = WhiteSpace.Normal;
            equivalents.style.marginTop = 8;
            scroll.Add(equivalents);

            int currentTab = 0;
            bool previewAlternative = PlayableKeyboardLayout.IsAlternative;
            var buttons = new Button[Titles.Length];
            var layoutButtons = new Button[2];
            layoutButtons[0] = OrbitalTheme.Action(ClassicTitle, () => Preview(false), "help-keyboard-classic");
            layoutButtons[1] = OrbitalTheme.Action(AlternativeTitle, () => Preview(true), "help-keyboard-alternative");
            foreach (var button in layoutButtons) layouts.Add(button);

            void Preview(bool useAlternative)
            {
                previewAlternative = useAlternative;
                Select(currentTab);
            }

            void Select(int selected)
            {
                currentTab = selected;
                scroll.scrollOffset = Vector2.zero;
                bool keyboard = selected == Titles.Length - 1;
                bool showAlternative = keyboard && previewAlternative;
                layouts.style.display = keyboard ? DisplayStyle.Flex : DisplayStyle.None;
                classicRotation.style.display = classicBaseCycle.style.display = keyboard && !showAlternative ? DisplayStyle.Flex : DisplayStyle.None;
                alternativeSheet.style.display = showAlternative ? DisplayStyle.Flex : DisplayStyle.None;
                MarkSelected(layoutButtons[0], !previewAlternative);
                MarkSelected(layoutButtons[1], previewAlternative);
                var texture = showAlternative ? null : Resources.Load<Texture2D>("ControlsHelp/" + Images[selected]);
                image.image = texture;
                if(texture!=null&&scroll.contentViewport.resolvedStyle.width>0)image.style.height=Mathf.Max(220,scroll.contentViewport.resolvedStyle.width*texture.height/texture.width,scroll.contentViewport.resolvedStyle.height);
                image.style.display = texture == null ? DisplayStyle.None : DisplayStyle.Flex;
                equivalents.style.display = selected < 4 && texture != null ? DisplayStyle.Flex : DisplayStyle.None;

                if (texture == null && !showAlternative)
                {
                    var error = scroll.Q<Label>("controls-help-image-error");
                    if (error == null)
                    {
                        error = OrbitalTheme.Text("Схема управления недоступна.", "orbital-muted");
                        error.name = "controls-help-image-error";
                        error.style.whiteSpace = WhiteSpace.Normal;
                        scroll.Add(error);
                    }
                    error.style.display = DisplayStyle.Flex;
                }
                else
                {
                    var error = scroll.Q<Label>("controls-help-image-error");
                    if (error != null) error.style.display = DisplayStyle.None;
                }

                for (int i = 0; i < buttons.Length; i++)
                    MarkSelected(buttons[i], i == selected);
                RefreshEquivalents();
            }

            void RefreshEquivalents()
            {
                if (equivalents.style.display == DisplayStyle.None) return;
                var pad = navigation.CurrentGamepad;
                var a = NativeControllerGlyph.Symbol("A", pad);
                var b = NativeControllerGlyph.Symbol("B", pad);
                var x = NativeControllerGlyph.Symbol("X", pad);
                var y = NativeControllerGlyph.Symbol("Y", pad);
                equivalents.text = a == "A" && b == "B" && x == "X" && y == "Y"
                    ? "Кнопки на схемах: A / B / X / Y"
                    : "На схемах — Xbox: A → " + a + " · B → " + b + " · X → " + x + " · Y → " + y;
            }

            for (int i = 0; i < Titles.Length; i++)
            {
                int selected = i;
                buttons[i] = OrbitalTheme.Action(Titles[i], () => Select(selected), "help-tab-" + i);
                buttons[i].style.flexGrow = 1;
                buttons[i].style.flexBasis = 0;
                buttons[i].style.minWidth = 120;
                tabs.Add(buttons[i]);
            }
            Select(0);
            equivalents.schedule.Execute(RefreshEquivalents).Every(250);

            Action back = () => { page.RemoveFromHierarchy(); closed(); };
            var backButton = OrbitalTheme.Action("Назад", back, "controls-back");
            backButton.style.height = 36;
            backButton.style.minHeight = 36;
            card.Add(backButton);
            var hints = OrbitalTheme.Text("", "orbital-hints");
            hints.style.marginTop = 4;
            card.Add(hints);
            navigation.SetScope(page, back, buttons[0], hints);
            return page;
        }

        private static void MarkSelected(Button button, bool selected)
        {
            button.style.color = selected ? OrbitalTheme.Cyan : OrbitalTheme.Ink;
            button.style.borderTopColor = selected ? OrbitalTheme.Cyan : OrbitalTheme.Line;
        }

        private static VisualElement BuildAlternativeKeyboardSheet()
        {
            var layout = PlayableKeyboardLayout.Alternative;
            var sheet = new VisualElement { name = "help-alternative-keyboard-sheet" };
            sheet.style.flexDirection = FlexDirection.Row;
            sheet.style.flexWrap = Wrap.Wrap;
            sheet.style.marginTop = 8;

            var keyboard = AddColumn("Клавиатура");
            AddBinding(keyboard, $"{layout.Up} {layout.Left} {layout.Down} {layout.Right}", "Движение камеры");
            AddBinding(keyboard, layout.Attack.ToString(), "Режим атаки · ЛКМ по земле для атаки в движении, по цели для прямой атаки");
            AddBinding(keyboard, layout.Stop.ToString(), "Стоп");
            AddBinding(keyboard, layout.Hold.ToString(), "Удерживать позицию");
            AddBinding(keyboard, "Home / Tab", "Сброс камеры / большая карта");
            AddBinding(keyboard, "R", "Следующая база");
            AddBinding(keyboard, "Esc", "Отмена / пауза");
            AddBinding(keyboard, "1–9", "Выбор группы · повтор ведёт камеру к группе");
            AddBinding(keyboard, "Ctrl / Shift + 1–9", "Назначить группу");
            AddBinding(keyboard, "0 / F2", "Вся армия");

            var mouse = AddColumn("Мышь");
            AddBinding(mouse, "ЛКМ", "Выбор / рамка");
            AddBinding(mouse, "ПКМ", "Контекстный приказ / отмена режима атаки");
            AddBinding(mouse, "Shift + приказ", "Добавить в цепочку");
            AddBinding(mouse, "Колесо", "Масштаб");
            AddBinding(mouse, "СКМ + движение влево или вправо", "Поворот камеры");
            AddBinding(mouse, "Край экрана", "Движение камеры");

            return sheet;

            VisualElement AddColumn(string title)
            {
                var column = new VisualElement();
                column.style.flexGrow = 1;
                column.style.flexBasis = 320;
                column.style.marginRight = 12;
                column.style.marginBottom = 10;
                column.Add(OrbitalTheme.Text(title, "settings-heading"));
                sheet.Add(column);
                return column;
            }

            void AddBinding(VisualElement column, string binding, string action)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.minHeight = 32;
                var key = OrbitalTheme.Text(binding, "orbital-muted");
                key.style.color = OrbitalTheme.Cyan;
                key.style.width = 132;
                key.style.flexShrink = 0;
                var label = OrbitalTheme.Text(action, "orbital-muted");
                label.style.whiteSpace = WhiteSpace.Normal;
                label.style.flexShrink = 1;
                row.Add(key);
                row.Add(label);
                column.Add(row);
            }
        }
    }
}
