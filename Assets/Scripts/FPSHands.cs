using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

// FPSHands : affiche les mains du joueur en vue FPS et les anime.
// À placer sur la MAIN CAMERA.
// - Si "Left Hand" / "Right Hand" sont vides, des mains low poly provisoires sont créées
//   automatiquement (formes simples) pour tester tout de suite.
// - Plus tard, glisse tes propres mains (modèles Blender) dans ces champs : les animations restent.
// Animations : balancement à la souris, ondulation en marchant, pose de sprint,
// réaction au saut et à l'atterrissage, respiration à l'arrêt.
public class FPSHands : MonoBehaviour
{
    [Header("Mains (vides = mains provisoires générées)")]
    [SerializeField] private Transform leftHand;
    [SerializeField] private Transform rightHand;
    [SerializeField] private Material handMaterial;               // vide = matériau couleur peau créé automatiquement
    [SerializeField] private Color placeholderColor = new Color(0.86f, 0.68f, 0.56f);

    [Header("Position des mains (par rapport à la caméra)")]
    [SerializeField] private Vector3 rightHandPosition = new Vector3(0.22f, -0.24f, 0.42f);
    [SerializeField] private Vector3 leftHandPosition = new Vector3(-0.22f, -0.24f, 0.42f);
    [SerializeField] private Vector3 rightHandRotation = new Vector3(-10f, -12f, 8f);
    [SerializeField] private Vector3 leftHandRotation = new Vector3(-10f, 12f, -8f);

    [Header("Balancement souris")]
    [SerializeField] private float swayAmount = 0.012f;          // décalage max (mètres)
    [SerializeField] private float swayRotation = 4f;            // inclinaison max (degrés)
    [SerializeField] private float swaySmooth = 8f;              // retour au centre

    [Header("Marche / sprint")]
    [SerializeField] private float walkBob = 0.012f;             // ondulation en marchant (mètres)
    [SerializeField] private float walkBobFrequency = 9f;
    [SerializeField] private float walkSpeedReference = 5f;
    [SerializeField] private Vector3 sprintOffset = new Vector3(0f, -0.07f, -0.03f); // mains plus basses en sprint
    [SerializeField] private float sprintTilt = 22f;             // mains inclinées vers le bas en sprint (degrés)

    [Header("Saut / atterrissage")]
    [SerializeField] private float airLag = 0.004f;              // les mains "traînent" selon la vitesse verticale
    [SerializeField] private float landingDip = 0.045f;          // creux à l'atterrissage (mètres)

    // [AJOUT] Baisser / lever les mains (style Cyberpunk) avec V
    [Header("Mains baissées (touche V)")]
    // [MODIFIÉ] nouvel Input System. Champ renommé : l'ancienne valeur (KeyCode) ne correspondait plus à V
    [SerializeField] private Key lowerHandsKey = Key.V;
    [SerializeField] private bool startLowered = false;          // mains baissées au lancement
    [SerializeField] private float lowerDuration = 0.35f;        // durée du mouvement (secondes)
    [SerializeField] private Vector3 loweredOffset = new Vector3(0.04f, -0.38f, -0.12f); // le long du corps, hors champ
    [SerializeField] private Vector3 loweredRotation = new Vector3(55f, 0f, 10f);        // poignets tournés vers le bas

    [Header("Respiration")]
    [SerializeField] private float breathAmount = 0.004f;
    [SerializeField] private float breathCycleSeconds = 4f;
    [SerializeField] private float tiredBreathAmount = 0.012f;      // [AJOUT] mains qui bougent en haletant
    [SerializeField] private float tiredBreathCycleSeconds = 1.1f;  // [AJOUT]

    private PlayerMovement playerMovement;
    private CharacterController characterController;
    private Transform playerTransform;

    private Vector3 swayPos;
    private Vector3 swayRot;
    private float bobPhase;
    private float breathPhase;
    private float fatigue;      // [AJOUT] 0 = reposé, 1 = à bout de souffle
    private float moveWeight;
    private float sprintWeight;
    private float verticalLag;
    private float landingOffset;
    private float landingVelocity;
    private bool wasGrounded = true;
    private int lastLandingCount;   // [AJOUT]
    private Vector3 lastPlayerPosition;

    // [AJOUT] Mains baissées
    private bool handsLowered;
    private float lowerProgress;   // 0 = levées, 1 = baissées

    public bool HandsLowered { get { return handsLowered; } }
    public void SetHandsLowered(bool lowered) { handsLowered = lowered; } // utilisable par d'autres scripts

    private void Start()
    {
        playerMovement = GetComponentInParent<PlayerMovement>();
        characterController = GetComponentInParent<CharacterController>();
        if (characterController != null) playerTransform = characterController.transform;
        if (playerTransform != null) lastPlayerPosition = playerTransform.position;

        // Les mains sont tout près de l'objectif : la caméra doit pouvoir les afficher
        Camera cam = GetComponent<Camera>();
        if (cam != null && cam.nearClipPlane > 0.05f)
        {
            cam.nearClipPlane = 0.03f;
            Debug.Log("FPSHands : Near Clip Plane de la caméra réglé à 0.03 pour afficher les mains.");
        }

        if (handMaterial == null) handMaterial = CreateSkinMaterial();

        if (rightHand == null) rightHand = BuildPlaceholderHand("Main droite", 1f);
        if (leftHand == null) leftHand = BuildPlaceholderHand("Main gauche", -1f);

        PrepareHand(rightHand);
        PrepareHand(leftHand);

        // [AJOUT]
        handsLowered = startLowered;
        lowerProgress = startLowered ? 1f : 0f;
    }

    private void LateUpdate()
    {
        float dt = ObjectInteraction.PlayerDeltaTime(); // pas affecté par SlowTime / FastTime
        if (dt <= 0f) return;

        bool controllerActive = characterController == null || characterController.enabled;

        // [AJOUT] V : baisse / lève les mains (pas pendant le rembobinage)
        if (controllerActive && GameInput.KeyDown(lowerHandsKey))
        {
            handsLowered = !handsLowered;
        }
        lowerProgress = Mathf.MoveTowards(lowerProgress, handsLowered ? 1f : 0f, dt / Mathf.Max(lowerDuration, 0.01f));
        float lowerWeight = Mathf.SmoothStep(0f, 1f, lowerProgress); // départ et arrivée en douceur

        // --- Balancement souris (les mains "traînent" derrière le regard) ---
        float mx = 0f, my = 0f;
        if (Cursor.lockState == CursorLockMode.Locked && controllerActive)
        {
            Vector2 look = GameInput.LookDelta; // [MODIFIÉ] nouvel Input System
            mx = Mathf.Clamp(look.x, -3f, 3f);
            my = Mathf.Clamp(look.y, -3f, 3f);
        }
        Vector3 targetSwayPos = new Vector3(-mx, -my, 0f) * swayAmount;
        Vector3 targetSwayRot = new Vector3(my, -mx, -mx) * swayRotation;
        float swayK = 1f - Mathf.Exp(-swaySmooth * dt);
        swayPos = Vector3.Lerp(swayPos, targetSwayPos, swayK);
        swayRot = Vector3.Lerp(swayRot, targetSwayRot, swayK);

        // --- Vitesse du joueur ---
        float speed = 0f;
        if (playerTransform != null)
        {
            Vector3 delta = playerTransform.position - lastPlayerPosition;
            lastPlayerPosition = playerTransform.position;
            delta.y = 0f;
            speed = delta.magnitude / dt;
            if (speed > 30f || !controllerActive) speed = 0f; // téléportation / rembobinage
        }

        bool grounded = playerMovement == null || playerMovement.IsGrounded;
        bool sprinting = playerMovement != null && playerMovement.IsSprinting;

        // --- Marche ---
        moveWeight = Mathf.MoveTowards(moveWeight, (grounded && speed > 0.3f) ? 1f : 0f, 6f * dt);
        float speedFactor = Mathf.Clamp(speed / Mathf.Max(walkSpeedReference, 0.01f), 0f, 1.8f);
        if (moveWeight > 0f) bobPhase += dt * walkBobFrequency * Mathf.Max(speedFactor, 0.5f);
        Vector3 bob = new Vector3(Mathf.Sin(bobPhase) * walkBob, Mathf.Abs(Mathf.Sin(bobPhase)) * walkBob, 0f)
                      * speedFactor * moveWeight;

        // --- Sprint ---
        sprintWeight = Mathf.MoveTowards(sprintWeight, sprinting ? 1f : 0f, 5f * dt);

        // --- Saut / atterrissage ---
        float vy = playerMovement != null ? playerMovement.VerticalVelocity : 0f;
        verticalLag = Mathf.Lerp(verticalLag, Mathf.Clamp(-vy * airLag, -0.05f, 0.05f), 1f - Mathf.Exp(-10f * dt));
        if (grounded) verticalLag = Mathf.Lerp(verticalLag, 0f, 1f - Mathf.Exp(-12f * dt));

        // [MODIFIÉ] choc à l'atterrissage proportionnel à la hauteur de chute (mains plus lourdes après un grappin)
        if (playerMovement != null)
        {
            if (playerMovement.LandingCount != lastLandingCount)
            {
                lastLandingCount = playerMovement.LandingCount;
                landingVelocity -= landingDip * 25f * Mathf.Lerp(0.6f, 2.2f, playerMovement.LandingImpact);
            }
        }
        else if (grounded && !wasGrounded)
        {
            landingVelocity -= landingDip * 25f;
        }
        wasGrounded = grounded;
        // ressort amorti qui ramène à 0
        landingVelocity += (-landingOffset * 180f - landingVelocity * 18f) * dt;
        landingOffset += landingVelocity * dt;

        // --- Respiration ---
        // [MODIFIÉ] essoufflement : respiration plus rapide et plus ample selon la fatigue
        float targetFatigue = playerMovement != null ? playerMovement.Fatigue01 : 0f;
        fatigue = Mathf.MoveTowards(fatigue, targetFatigue, (targetFatigue > fatigue ? 2f : 0.35f) * dt);
        float cycle = Mathf.Lerp(breathCycleSeconds, tiredBreathCycleSeconds, fatigue);
        breathPhase += dt * (2f * Mathf.PI / Mathf.Max(cycle, 0.3f));
        float breathWeight = Mathf.Max(1f - moveWeight, fatigue * 0.6f);
        float breath = Mathf.Sin(breathPhase) * Mathf.Lerp(breathAmount, tiredBreathAmount, fatigue) * breathWeight;

        // --- Application ---
        // [MODIFIÉ] mains baissées : la pose de sprint s'efface, les mains descendent le long du corps
        float raised = 1f - lowerWeight;
        Vector3 common = swayPos + bob + sprintOffset * (sprintWeight * raised)
                         + new Vector3(0f, verticalLag + landingOffset + breath, 0f);
        Vector3 commonRot = swayRot + new Vector3(sprintTilt * sprintWeight * raised, 0f, 0f);

        ApplyPose(rightHand, rightHandPosition, rightHandRotation, common + LoweredOffset(1f) * lowerWeight,
                  commonRot + LoweredRotation(1f) * lowerWeight, 1f);
        ApplyPose(leftHand, leftHandPosition, leftHandRotation, common + LoweredOffset(-1f) * lowerWeight,
                  commonRot + LoweredRotation(-1f) * lowerWeight, -1f);

        // [AJOUT] mains complètement baissées : on les cache (rien ne dépasse en bas de l'écran)
        SetHandsVisible(lowerProgress < 0.999f);
    }

    // [AJOUT] Décalage "mains baissées", en miroir pour la main gauche
    private Vector3 LoweredOffset(float side)
    {
        return new Vector3(loweredOffset.x * side, loweredOffset.y, loweredOffset.z);
    }

    private Vector3 LoweredRotation(float side)
    {
        return new Vector3(loweredRotation.x, loweredRotation.y * side, loweredRotation.z * side);
    }

    private bool handsVisible = true;

    private void SetHandsVisible(bool visible)
    {
        if (visible == handsVisible) return;
        handsVisible = visible;
        foreach (Transform hand in new Transform[] { leftHand, rightHand })
        {
            if (hand == null) continue;
            foreach (Renderer rend in hand.GetComponentsInChildren<Renderer>(true))
            {
                rend.enabled = visible;
            }
        }
    }

    private void ApplyPose(Transform hand, Vector3 basePos, Vector3 baseRot, Vector3 offset, Vector3 rotOffset, float side)
    {
        if (hand == null) return;
        // Le balancement gauche/droite est inversé pour la main gauche : mouvement plus naturel
        Vector3 o = new Vector3(offset.x * (side > 0f ? 1f : 0.8f), offset.y, offset.z);
        Vector3 r = new Vector3(rotOffset.x, rotOffset.y, rotOffset.z * side);
        hand.localPosition = basePos + o;
        hand.localRotation = Quaternion.Euler(baseRot + r);
    }

    // Les mains ne doivent jamais bloquer le regard (raycast des tags) ni projeter d'ombre étrange
    private void PrepareHand(Transform hand)
    {
        if (hand == null) return;
        if (hand.parent != transform) hand.SetParent(transform, false);

        foreach (Transform t in hand.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = 2; // "Ignore Raycast" : le regard passe à travers les mains
        }
        foreach (Collider c in hand.GetComponentsInChildren<Collider>(true))
        {
            Destroy(c);
        }
        foreach (Renderer rend in hand.GetComponentsInChildren<Renderer>(true))
        {
            rend.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    // --- Mains provisoires low poly (en attendant un modèle Blender) ---
    private Transform BuildPlaceholderHand(string handName, float side)
    {
        Transform root = new GameObject(handName).transform;
        root.SetParent(transform, false);

        // Avant-bras (part vers l'arrière, hors de l'écran)
        AddPart(root, PrimitiveType.Capsule, "Avant-bras",
                new Vector3(0f, -0.01f, -0.16f), new Vector3(90f, 0f, 0f), new Vector3(0.065f, 0.13f, 0.065f));

        // Paume
        AddPart(root, PrimitiveType.Cube, "Paume",
                new Vector3(0f, 0f, 0.02f), Vector3.zero, new Vector3(0.085f, 0.03f, 0.095f));

        // 4 doigts légèrement repliés
        for (int i = 0; i < 4; i++)
        {
            float x = (-0.0315f + i * 0.021f) * side;
            float length = (i == 1 || i == 2) ? 0.062f : 0.052f;
            AddPart(root, PrimitiveType.Cube, "Doigt " + (i + 1),
                    new Vector3(x, -0.006f, 0.068f + length * 0.4f), new Vector3(18f, 0f, 0f),
                    new Vector3(0.017f, 0.018f, length));
        }

        // Pouce, côté intérieur
        AddPart(root, PrimitiveType.Cube, "Pouce",
                new Vector3(-0.05f * side, -0.004f, 0.035f), new Vector3(10f, -35f * side, 0f),
                new Vector3(0.02f, 0.02f, 0.05f));

        return root;
    }

    private void AddPart(Transform parent, PrimitiveType type, string partName, Vector3 pos, Vector3 rot, Vector3 scale)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = pos;
        part.transform.localRotation = Quaternion.Euler(rot);
        part.transform.localScale = scale;

        Collider c = part.GetComponent<Collider>();
        if (c != null) Destroy(c);

        Renderer rend = part.GetComponent<Renderer>();
        if (rend != null) rend.sharedMaterial = handMaterial;
    }

    private Material CreateSkinMaterial()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        Material mat = new Material(shader);
        mat.name = "Peau (provisoire)";
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", placeholderColor);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", placeholderColor);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.2f);
        return mat;
    }
}