[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Spacewars.Foundation.EditModeTests")]

namespace Spacewars.Presentation
{
    internal static class BotBanterLines
    {
        internal readonly struct Line
        {
            internal readonly string Key, Text;
            internal Line(string suffix, string text) { Key = "banter-" + suffix; Text = text; }
        }

        internal static readonly Line[] All =
        {
            new Line("played","Хорошо сыграно"),
            new Line("move","Красивый ход"),
            new Line("cover","Спасибо, что прикрыл"),
            new Line("lucky","Тебе просто повезло"),
            new Line("all","И это всё?"),
            new Line("retry","Попробуй ещё раз"),
            new Line("turn","Теперь моя очередь"),
            new Line("mercy","Поблажек не жди"),
            new Line("tower","Эту вышку я верну"),
            new Line("challenge","Иду на вы!"),
        };
    }
}
