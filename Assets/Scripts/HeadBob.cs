using UnityEngine;

// HeadBob : mouvement de marche de la caméra, pensé comme un CORPS qui marche.
// À placer sur la CAMÉRA (enfant du Player).
// [MODIFIÉ] La tête est collée au corps : elle ne pivote plus seule.
// Le mouvement vient de l'axe des épaules : léger balancement gauche / droite à chaque foulée,
// accentué en courant, avec une très petite montée / descente et une inclinaison minime des épaules.
// L'oscillation est retirée au début de chaque frame puis réappliquée à la fin :
// aucun conflit avec CameraController (souris), PlayerMovement ou ObjectInteraction.
[DefaultExecutionOrder(-100)]
public class HeadBob : MonoBehaviour
{
    [Header("Références (trouvées automatiquement si vides)")]
    [SerializeField] private PlayerMovement playerMovement;
    [SerializeField] private CharacterController characterController;

    // [MODIFIÉ] Champs renommés : Unity prend ces nouvelles valeurs au lieu des anciennes
    [Header("Rythme")]
    [SerializeField] private float walkSpeedReference = 5f;   // vitesse de marche "normale" (m/s)
    [SerializeField] private float walkStepsPerSecond = 1.9f; // pas par seconde en marchant
    [SerializeField] private float runStepsPerSecond = 2.6f;  // pas par seconde en sprint

    [Header("Marche (épaules)")]
    [SerializeField] private float walkShoulderSway = 0.012f; // balancement gauche / droite (mètres)
    [SerializeField] private float walkBounce = 0.008f;       // montée / descente (mètres)
    [SerializeField] private float walkShoulderTilt = 0.2f;   // inclinaison des épaules (degrés, minime)

    [Header("Course (Shift)")]
    [SerializeField] private float runShoulderSway = 0.03f;   // balancement accentué en courant
    [SerializeField] private float runBounce = 0.016f;
    [SerializeField] private float runShoulderTilt = 0.5f;

    [Header("Accroupi")]
    [SerializeField] private float crouchFactor = 0.6f;       // mouvement réduit accroupi

    [Header("Respiration (à l'arrêt)")]
    [SerializeField] private float breathCycleSeconds = 4f;
    [SerializeField] private float breathAmplitude = 0.006f;  // mètres

    // [AJOUT] Essoufflement : respiration rapide et ample quand l'endurance est basse
    [Header("Essoufflement")]
    [SerializeField] private float tiredBreathCycleSeconds = 1.1f; // respiration haletante
    [SerializeField] private float tiredBreathAmplitude = 0.022f;  // mètres
    [SerializeField] private float tiredBreathWhileMoving = 0.6f;  // on halète aussi en marchant (0 à 1)

    // [AJOUT] Atterrissage : la tête se tasse puis remonte, selon la hauteur de chute (vertical uniquement)
    [Header("Atterrissage")]
    [SerializeField] private float landingDip = 0.14f;        // creux maximal (mètres) pour une très grosse chute
    [SerializeField] private float landingStiffness = 110f;   // ressort : plus haut = remonte plus vite
    [SerializeField] private float landingDamping = 17f;      // amorti : plus bas = petit rebond

    [Header("Transitions")]
    [SerializeField] private float blendSpeed = 4f;           // passage arrêt <-> marche
    [SerializeField] private float runBlendSpeed = 3f;        // passage marche <-> course
    [SerializeField] private float smoothing = 10f;           // adoucit le mouvement

    private Vector3 appliedOffset = Vector3.zero;
    private Quaternion appliedRotation = Quaternion.identity;

    private Transform playerTransform;
    private Vector3 lastPlayerPosition;
    private float stridePhase = 0f;   // un tour complet = 2 pas (pied gauche + pied droit)
    private float breathPhase = 0f;
    private float moveWeight = 0f;    // 0 = arrêt, 1 = en mouvement
    private float runWeight = 0f;     // 0 = marche, 1 = course
    private Vector3 smoothedOffset = Vector3.zero;
    private float smoothedTilt = 0f;
    private int lastLandingCount;     // [AJOUT]
    private float landingOffset;      // [AJOUT]
    private float landingVelocity;    // [AJOUT]
    private float fatigue = 0f;       // [AJOUT] 0 = reposé, 1 = à bout de souffle (lissé)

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

    private void Update()
    {
        RemoveApplied();
    }

    private void LateUpdate()
    {
        float dt = ObjectInteraction.PlayerDeltaTime(); // pas affecté par SlowTime / FastTime
        if (dt <= 0f) return;

        Vector3 delta = playerTransform.position - lastPlayerPosition;
        lastPlayerPosition = playerTransform.position;
        delta.y = 0f;
        float speed = delta.magnitude / dt;

        bool controllerActive = characterController == null || characterController.enabled;
        bool grounded = playerMovement == null || playerMovement.IsGrounded;
        bool crouching = playerMovement != null && playerMovement.IsCrouching;

        // Sprint (Shift) ou vitesse nettement au-dessus de la marche (tag Backward…)
        bool running = (playerMovement != null && playerMovement.IsSprinting) || speed > walkSpeedReference * 1.3f;

        if (speed > 30f || !controllerActive) speed = 0f; // téléportation / rembobinage

        moveWeight = Mathf.MoveTowards(moveWeight, (grounded && speed > 0.3f) ? 1f : 0f, blendSpeed * dt);
        runWeight = Mathf.MoveTowards(runWeight, running ? 1f : 0f, runBlendSpeed * dt);

        // --- Rythme des pas ---
        float cadence = Mathf.Lerp(walkStepsPerSecond, runStepsPerSecond, runWeight);
        if (moveWeight > 0f) stridePhase += dt * cadence * Mathf.PI; // 2 pas = 2π

        // --- Amplitudes : marche -> course ---
        float crouchK = crouching ? crouchFactor : 1f;
        float sway = Mathf.Lerp(walkShoulderSway, runShoulderSway, runWeight) * crouchK;
        float bounce = Mathf.Lerp(walkBounce, runBounce, runWeight) * crouchK;
        float tilt = Mathf.Lerp(walkShoulderTilt, runShoulderTilt, runWeight) * crouchK;

        float side = Mathf.Sin(stridePhase);              // le corps passe d'un pied d'appui à l'autre
        float step = Mathf.Cos(stridePhase * 2f);         // un rebond par pas

        // Le corps se déplace vers le pied d'appui ; les épaules s'inclinent très légèrement avec lui
        float x = side * sway;
        float y = -step * bounce;
        float z = -side * tilt;

        // --- Respiration (calme -> haletante selon la fatigue) ---
        // [AJOUT] la fatigue monte vite et redescend lentement : on reprend son souffle progressivement
        float targetFatigue = playerMovement != null ? playerMovement.Fatigue01 : 0f;
        fatigue = Mathf.MoveTowards(fatigue, targetFatigue, (targetFatigue > fatigue ? 2f : 0.35f) * dt);

        float cycle = Mathf.Lerp(breathCycleSeconds, tiredBreathCycleSeconds, fatigue);
        float breathAmp = Mathf.Lerp(breathAmplitude, tiredBreathAmplitude, fatigue);
        breathPhase += dt * (2f * Mathf.PI / Mathf.Max(cycle, 0.3f));
        float breathY = Mathf.Sin(breathPhase) * breathAmp;

        float w = moveWeight;
        float breathWeight = Mathf.Max(1f - w, fatigue * tiredBreathWhileMoving); // [MODIFIÉ]
        Vector3 targetOffset = new Vector3(x * w, y * w + breathY * breathWeight, 0f);
        float targetTilt = z * w;

        if (!controllerActive)
        {
            targetOffset = Vector3.zero;
            targetTilt = 0f;
        }

        float k = 1f - Mathf.Exp(-smoothing * dt);
        smoothedOffset = Vector3.Lerp(smoothedOffset, targetOffset, k);
        smoothedTilt = Mathf.Lerp(smoothedTilt, targetTilt, k);

        // Seule rotation : la petite inclinaison des épaules (aucun pivot ni hochement de tête)
        Quaternion rot = controllerActive ? Quaternion.Euler(0f, 0f, smoothedTilt) : Quaternion.identity;

        // [AJOUT] Atterrissage : impulsion vers le bas puis ressort amorti
        if (playerMovement != null && playerMovement.LandingCount != lastLandingCount)
        {
            lastLandingCount = playerMovement.LandingCount;
            float springFreq = Mathf.Sqrt(landingStiffness);
            landingVelocity -= landingDip * playerMovement.LandingImpact * springFreq * 2.7f;
        }
        landingVelocity += (-landingOffset * landingStiffness - landingVelocity * landingDamping) * dt;
        landingOffset += landingVelocity * dt;
        if (!controllerActive) { landingOffset = 0f; landingVelocity = 0f; }

        Vector3 finalOffset = smoothedOffset + new Vector3(0f, landingOffset, 0f);
        transform.localPosition += finalOffset;
        transform.localRotation = transform.localRotation * rot;
        appliedOffset = finalOffset;
        appliedRotation = rot;
    }

    private void RemoveApplied()
    {
        transform.localPosition -= appliedOffset;
        transform.localRotation = transform.localRotation * Quaternion.Inverse(appliedRotation);
        appliedOffset = Vector3.zero;
        appliedRotation = Quaternion.identity;
    }

    private void OnDisable()
    {
        RemoveApplied();
    }
}