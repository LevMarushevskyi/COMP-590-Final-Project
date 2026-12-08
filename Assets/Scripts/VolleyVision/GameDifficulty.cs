using System;
using UnityEngine;

public enum Difficulty { Easy, Hard }

public static class GameDifficulty
{
    public static Difficulty Current { get; private set; } = Difficulty.Hard;
    public static bool IsEasy => Current == Difficulty.Easy;
    public static event Action<Difficulty> Changed;

    public static void Set(Difficulty d)
    {
        bool changed = d != Current;
        Current = d;
        Debug.Log($"[GameDifficulty] {d}");
        if (changed) Changed?.Invoke(d);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Current = Difficulty.Hard;
        Changed = null;
    }
}
