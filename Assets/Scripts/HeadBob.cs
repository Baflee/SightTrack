using UnityEngine;

// HeadBob : la caméra ondule en marchant et respire à l'arrêt.
// À placer sur la CAMÉRA (enfant du Player). Ne touche qu'à la position locale de la caméra,
// jamais à sa rotation : aucun conflit avec CameraController, PlayerMovement ou ObjectInteraction.
// Tourne avant les autres scripts pour retirer l'oscillation de la frame précédente,
// puis la réapplique en LateUpdate, après tout le monde.
[DefaultExecutionOrder(-100)]
public class HeadBob : MonoBehaviour
{
    [Header("Références (trouvées automatiquement si vides)")]
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private CharacterController characterController;

    [Header("Marche")]
    [SerializeField] private float walkSpeedReference = 5f;   // vitesse à laquelle le bob est "normal" (m/s)
    [SerializeField] private float bobFrequency = 9f;          // vitesse de l'ondulation à vitesse normale
    [SerializeField] private float bobVertical = 0.045f;       // amplitude haut/bas (mètres)
    [SerializeField] private float bobHorizontal = 0.025f;     // amplitude gauche/droite (mètres)
    [SerializeField] private float maxSpeedFactor = 1.6f;      // limite le bob quand on va très vite (Backward)

    [Header("Accroupi")]
    [SerializeField] private float crouchAmplitudeFactor = 0.6f;
    [SerializeField] private float crouchFrequencyFactor = 0.7f;

    [Header("Respiration (à l'arrêt)")]
    [SerializeField] private float breathCycleSeconds = 4f;    // une inspiration + expiration
    [SerializeField] private float breathAmplitude = 0.008f;   // très léger (mètres)

    [Header("Transitions")]
    [SerializeField] private float blendSpeed = 6f;            // vitesse de passage marche <-> arrêt

    private Vector3 appliedOffset = Vector3.zero;  // décalage appliqué à la frame précédente
    private Vector3 lastPlayerPosition;
    private Transform playerTransform;
    private float bobPhase = 0f;
    private float breathPhase = 0f;
    private float moveWeight = 0f;                 // 0 = arrêt, 1 = marche

    private void Start()
    {
        if (playerMovement == null) playerMovement = GetComponentInParent<PlayerMovement>();
        if (characterController == null) characterController = GetComponentInParent<CharacterController>();

        if (characterController != null) playerTransform = characterController.transform;
        else if (playerMovement != null) playerTransform = playerMovement.transform;

        if (playerTransform == null)
        {
            Debug.LogWarning("HeadBob : joueur introuvable. Mets la caméra en enfant du Player, ou remplis les références.");
            enabled = false;
            return;
        }

        lastPlayerPosition = playerTransform.position;
    }

    // Avant tous les autres scripts : on retire l'oscillation de la frame précédente,
    // pour que les autres scripts travaillent sur la vraie position de la caméra.
    private void Update()
    {
        transform.localPosition -= appliedOffset;
        appliedOffset = Vector3.zero;
    }

    // Après tous les autres scripts : on calcule et on applique la nouvelle oscillation.
    private void LateUpdate()
    {
        float dt = ObjectInteraction.PlayerDeltaTime(); // pas affecté par SlowTime / FastTime
        if (dt <= 0f) return;

        // Vitesse horizontale réelle du joueur (ZQSD ou tags du regard)
        Vector3 delta = playerTransform.position - lastPlayerPosition;
        lastPlayerPosition = playerTransform.position;
        delta.y = 0f;
        float speed = delta.magnitude / dt;

        bool controllerActive = characterController == null || characterController.enabled;
        bool grounded = playerMovement == null || playerMovement.IsGrounded;
        bool crouching = playerMovement != null && playerMovement.IsCrouching;

        // Téléportation ou rembobinage : vitesse irréaliste sur une frame, on l'ignore
        if (speed > 30f || !controllerActive) speed = 0f;

        // Marche ou arrêt (transition douce)
        float targetWeight = (grounded && speed > 0.3f) ? 1f : 0f;
        moveWeight = Mathf.MoveTowards(moveWeight, targetWeight, blendSpeed * dt);

        // --- Ondulation de marche ---
        float speedFactor = Mathf.Clamp(speed / Mathf.Max(walkSpeedReference, 0.01f), 0f, maxSpeedFactor);
        float freq = bobFrequency * (crouching ? crouchFrequencyFactor : 1f);
        float amp = crouching ? crouchAmplitudeFactor : 1f;

        if (moveWeight > 0f)
        {
            bobPhase += dt * freq * Mathf.Max(speedFactor, 0.5f);
        }

        // Le haut/bas va deux fois plus vite que le gauche/droite : un pas à chaque creux
        float bobX = Mathf.Sin(bobPhase) * bobHorizontal * amp * speedFactor;
        float bobY = Mathf.Sin(bobPhase * 2f) * bobVertical * amp * speedFactor;

        // --- Respiration à l'arrêt ---
        breathPhase += dt * (2f * Mathf.PI / Mathf.Max(breathCycleSeconds, 0.5f));
        float breathY = Mathf.Sin(breathPhase) * breathAmplitude * (crouching ? 0.8f : 1f);

        // Mélange : marche quand on bouge, respiration quand on est immobile
        Vector3 offset = new Vector3(bobX * moveWeight, bobY * moveWeight + breathY * (1f - moveWeight), 0f);

        // Pas d'oscillation pendant le rembobinage (controller coupé)
        if (!controllerActive) offset = Vector3.zero;

        transform.localPosition += offset;
        appliedOffset = offset;
    }

    // Si le script est désactivé, la caméra revient exactement à sa place
    private void OnDisable()
    {
        transform.localPosition -= appliedOffset;
        appliedOffset = Vector3.zero;
    }
}