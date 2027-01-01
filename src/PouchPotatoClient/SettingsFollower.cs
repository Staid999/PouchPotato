using System;
using UnityEngine;

namespace PouchPotato.Client;

/// <summary>Looks twice a second whether config.json was changed somewhere else. On a game object, because the F12 page can only be changed between frames.</summary>
public sealed class SettingsFollower : MonoBehaviour
{
    private static long _next;

    /// <summary>What to do each time.</summary>
    internal static Action Look { get; set; }

    /// <summary>For the game, which makes these itself.</summary>
    public SettingsFollower(IntPtr pointer) : base(pointer)
    {
    }

    private void Update()
    {
        if (Environment.TickCount64 >= _next)
        {
            _next = Environment.TickCount64 + 500;
            Look?.Invoke();
        }
    }
}
