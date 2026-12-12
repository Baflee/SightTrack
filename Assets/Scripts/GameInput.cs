using UnityEngine;
using UnityEngine.InputSystem;

// GameInput : toutes les commandes du joueur au même endroit, avec le nouvel Input System.
// Aucun composant à poser : les scripts lisent directement GameInput.Move, GameInput.JumpPressed, etc.
// Pour ajouter une manette ou changer une touche plus tard, c'est ici et nulle part ailleurs.
//
// Les touches sont lues par POSITION sur le clavier : la touche "W" du code = Z sur un clavier AZERTY.
// ZQSD marche donc tout seul en AZERTY (et WASD en QWERTY).
public static class GameInput
{
    // Même échelle que l'ancien Input Manager ("Mouse X" = déplacement x 0.1) : ta sensibilité ne change pas
    private const float MouseScale = 0.1f;

    // Même lissage que l'ancien Input Manager (Gravity 3, Sensitivity 3, Snap)
    private const float MoveSmoothing = 3f;

    private static Vector2 smoothedMove;
    private static int lastMoveFrame = -1;

    // --- Déplacement (ZQSD / flèches), lissé comme Input.GetAxis ---
    public static Vector2 Move
    {
        get
        {
            if (lastMoveFrame != Time.frameCount)
            {
                lastMoveFrame = Time.frameCount;
                Vector2 raw = RawMove();
                float dt = Time.unscaledDeltaTime;
                smoothedMove.x = SmoothAxis(smoothedMove.x, raw.x, dt);
                smoothedMove.y = SmoothAxis(smoothedMove.y, raw.y, dt);
            }
            return smoothedMove;
        }
    }

    // --- Souris ---
    public static Vector2 LookDelta
    {
        get { return Mouse.current != null ? Mouse.current.delta.ReadValue() * MouseScale : Vector2.zero; }
    }

    public static bool ClickPressed
    {
        get { return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame; }
    }

    // --- Actions ---
    public static bool JumpPressed { get { return KeyDown(Key.Space); } }
    public static bool SprintHeld { get { return KeyHeld(Key.LeftShift); } }
    public static bool CrouchHeld { get { return KeyHeld(Key.LeftCtrl); } }
    public static bool PausePressed { get { return KeyDown(Key.Escape); } }
    public static bool SensitivityUpPressed { get { return KeyDown(Key.NumpadPlus); } }
    public static bool SensitivityDownPressed { get { return KeyDown(Key.NumpadMinus); } }

    // --- Outils ---
    public static bool KeyDown(Key key)
    {
        return Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;
    }

    public static bool KeyHeld(Key key)
    {
        return Keyboard.current != null && Keyboard.current[key].isPressed;
    }

    private static Vector2 RawMove()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return Vector2.zero;

        float x = 0f, y = 0f;
        if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
        if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;   // Q en AZERTY
        if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;      // Z en AZERTY
        if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
        return new Vector2(x, y);
    }

    private static float SmoothAxis(float current, float target, float dt)
    {
        // "Snap" : changer de sens repart de 0 immédiatement, comme l'ancien système
        if (target != 0f && current != 0f && Mathf.Sign(target) != Mathf.Sign(current)) current = 0f;
        return Mathf.MoveTowards(current, target, MoveSmoothing * dt);
    }
}