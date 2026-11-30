using UnityEngine;
using UnityEngine.InputSystem;

namespace Spacewars.Input
{
    public readonly struct PlayableKeyboardLayout
    {
        public const string PreferenceKey = "spacewars.controls.keyboardLayout";
        public static readonly PlayableKeyboardLayout Classic = new PlayableKeyboardLayout(
            Key.UpArrow, Key.LeftArrow, Key.DownArrow, Key.RightArrow, Key.A, Key.S, Key.H);
        public static readonly PlayableKeyboardLayout Alternative = new PlayableKeyboardLayout(
            Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.F);

        public static bool IsAlternative => PlayerPrefs.GetInt(PreferenceKey) == 1;
        public static PlayableKeyboardLayout Current => IsAlternative ? Alternative : Classic;

        public readonly Key Up, Left, Down, Right, Attack, Stop, Hold;

        private PlayableKeyboardLayout(Key up, Key left, Key down, Key right, Key attack, Key stop, Key hold)
        {
            Up = up;
            Left = left;
            Down = down;
            Right = right;
            Attack = attack;
            Stop = stop;
            Hold = hold;
        }
    }
}
