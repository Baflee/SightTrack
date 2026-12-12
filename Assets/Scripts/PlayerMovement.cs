using UnityEngine;
using System.Collections;

// PlayerMovement : contrôles clavier du joueur (ZQSD, Espace, Ctrl) + SEULE gravité du joueur.
// ObjectInteraction (tags du regard) s'appuie dessus pour le saut, l'accroupissement et le sol.
public class PlayerMovement : MonoBehaviour
{
    [Header("Déplacement (ZQSD)")]
    public float moveSpeed = 5f;
    public float crouchSpeed = 2.5f;

    // [AJOUT] Sprint (Shift gauche maintenu)
    [Header("Sprint (Shift)")]
    [SerializeField] private float sprintSpeed = 8f;            // vitesse en sprint (m/s)
    [SerializeField] private float speedChangeRate = 20f;       // passage marche <-> sprint (m/s par seconde)
    [SerializeField] private bool sprintOnlyForward = true;     // sprint seulement en avançant (Z), pas en reculant ni en pas chassé

    // [AJOUT] Endurance : le sprint s'épuise et se recharge
    [Header("Endurance")]
    [SerializeField] private float maxStamina = 100f;
    // [MODIFIÉ] endurance plus dure à vider : 12/s au lieu de 20/s (≈ 8 s de sprint au lieu de 5)
    // (champ renommé pour que Unity prenne la nouvelle valeur)
    [SerializeField] private float sprintStaminaDrain = 12f;
    // [MODIFIÉ] recharge selon ce que fait le joueur : beaucoup plus rapide à l'arrêt qu'en marchant
    [SerializeField] private float staminaRegenStanding = 25f;  // regain par seconde immobile (≈ 4 s pour tout récupérer)
    [SerializeField] private float staminaRegenWalking = 7f;    // regain par seconde en marchant (≈ 14 s)
    [SerializeField] private float standingSpeedThreshold = 0.3f; // en dessous (m/s), on considère le joueur immobile

    // [AJOUT] Reprise du souffle progressive (essoufflement de HeadBob, FPSHands, DynamicFOV)
    [Header("Reprise du souffle")]
    [SerializeField] private float breathRecoveryStanding = 6f;  // secondes pour retrouver un souffle calme, immobile
    [SerializeField] private float breathRecoveryWalking = 12f;  // secondes en continuant à marcher

    // [AJOUT] Épuisement : le joueur ralentit vraiment quand il est essoufflé
    [Header("Épuisement")]
    [Range(0.2f, 1f)]
    [SerializeField] private float exhaustedSpeedMultiplier = 0.55f; // vitesse à bout de souffle (0.55 = 55 %)
    [SerializeField] private float regenDelay = 1f;             // pause avant que la recharge commence (secondes)
    [SerializeField] private float exhaustedThreshold = 30f;    // à bout de souffle : sprint bloqué jusqu'à ce niveau
    // [MODIFIÉ] saut moins coûteux : 10 au lieu de 15 (champ renommé pour que Unity prenne la nouvelle valeur)
    [SerializeField] private float jumpCost = 10f;              // coût d'un saut au sol (Espace)
    [SerializeField] private bool showStaminaBar = true;        // barre en bas à gauche de l'écran

    [Header("Saut (Espace) et gravité")]
    public float jumpForce = 5f;      // hauteur du saut en mètres
    // [MODIFIÉ] Gravité du joueur = gravité du projet (Edit > Project Settings > Physics > Gravity),
    // la même que celle des objets physiques : une seule source, aucun conflit.
    [SerializeField] private bool useProjectGravity = true;
    [SerializeField] private float gravityMultiplier = 1f;  // 1 = même gravité que les objets ; 1.5 = joueur plus "lourd"
    public float gravity = -9.81f;    // utilisée seulement si useProjectGravity est décoché

    // [AJOUT] gravité réellement appliquée au joueur
    // [MODIFIÉ] gravité normale du joueur, sans perk
    public float BaseGravity
    {
        get { return useProjectGravity ? Physics.gravity.y * gravityMultiplier : gravity; }
    }

    // [MODIFIÉ] gravité réellement appliquée (réduite par PerkLowGravity)
    public float CurrentGravity
    {
        get { return BaseGravity * (perkLowGravity ? lowGravityMultiplier : 1f); }
    }

    [Header("Accroupi (Ctrl)")]
    public float crouchHeight = 1f;
    [SerializeField] private float crouchTransitionDuration = 0.2f; // [AJOUT] durée de la transition (secondes)

    // [AJOUT] Perks du joueur, activés par ObjectInteraction (tags PerkLowGravity / PerkDoubleJump / PerkSpeed)
    // [AJOUT] Atterrissage : la force du choc dépend de la vitesse de chute
    [Header("Atterrissage")]
    [SerializeField] private float landingMinFallSpeed = 4f;    // en dessous (m/s) : pas de choc
    [SerializeField] private float landingMaxFallSpeed = 18f;   // à partir de là : choc maximal
    [Range(0f, 1f)]
    [SerializeField] private float landingSlowdown = 0.5f;      // ralentissement après une grosse chute (0.5 = -50 %)
    [SerializeField] private float landingRecoveryTime = 0.4f;  // durée du ralentissement (secondes)

    [Header("Perks joueur")]
    [SerializeField] private float lowGravityMultiplier = 0.35f;     // gravité à 35 % : sauts lunaires
    [SerializeField] private int extraAirJumps = 1;                  // sauts supplémentaires en l'air (PerkDoubleJump)
    [Range(0f, 1f)]
    [SerializeField] private float airJumpCostFactor = 0f;           // coût du double saut (0 = gratuit, 1 = comme un saut)
    [SerializeField] private float speedPerkMultiplier = 1.5f;       // vitesse x1.5 (PerkSpeed)
    [SerializeField] private float speedPerkStaminaFactor = 0.5f;    // l'endurance se vide 2x moins vite (PerkSpeed)

    // [AJOUT] Grappin du regard (PerkGrapple -> surfaces GrapplePoint), déclenché par ObjectInteraction
    [Header("Grappin (PerkGrapple)")]
    // [MODIFIÉ] traction physique : le câble accélère le joueur, la gravité courbe la trajectoire, l'élan est conservé
    [SerializeField] private float grapplePull = 45f;           // force de traction (m/s²) : plus haut = plus nerveux
    [SerializeField] private float grappleMaxSpeed = 24f;       // vitesse maximale pendant la traction
    [Range(0f, 1f)]
    [SerializeField] private float grappleGravity = 0.5f;       // part de gravité pendant la traction (courbe en arc)
    [Range(0f, 1f)]
    [SerializeField] private float grappleKeepMomentum = 0.35f; // élan conservé en lâchant (0 = arrêt net)
    [SerializeField] private float airMomentumDrag = 4f;        // l'élan s'épuise en l'air...
    [SerializeField] private float groundMomentumDrag = 12f;    // ...et vite au sol
    [SerializeField] private float grappleStopDistance = 1.2f;  // arrêt à cette distance du point
    [SerializeField] private float grappleEndHop = 1f;          // petit bond à l'arrivée pour se hisser (mètres)
    [SerializeField] private float grappleMaxTime = 2.5f;       // sécurité : le grappin lâche après ce temps
    [SerializeField] private bool showGrappleLine = true;       // câble visible
    [SerializeField] private Color grappleLineColor = new Color(0.7f, 0.95f, 1f);

    [Header("Debug")]
    [SerializeField] private bool logGroundState = false; // [MODIFIÉ] le log à chaque frame est maintenant désactivé par défaut

    private CharacterController characterController;
    private Vector3 velocity;
    private bool isGrounded;
    private bool isCrouching;
    private bool isJumping;

    // [AJOUT] Perks actifs (mis à jour chaque frame par ObjectInteraction)
    private bool perkLowGravity;
    private bool perkDoubleJump;
    private bool perkSpeed;
    private int airJumpsUsed;

    // [AJOUT] Atterrissage
    private bool wasGrounded = true;
    private float lowestAirVelocity;           // vitesse de chute la plus forte depuis le décollage
    private float landingSlowTimer;
    private float landingSlowAmount;

    // Choc du dernier atterrissage (0 = léger, 1 = très lourd) et compteur : HeadBob, FPSHands, FPSLegs réagissent
    public float LandingImpact { get; private set; }
    public int LandingCount { get; private set; }

    // [AJOUT] Grappin
    private bool isGrappling;
    private Vector3 grapplePoint;
    private float grappleTimer;
    private float grappleStuckTimer;
    private LineRenderer grappleLine;
    private Vector3 grappleVelocity;           // [AJOUT] vitesse pendant la traction
    private Vector3 airMomentum;               // [AJOUT] élan horizontal conservé après le grappin

    public bool IsGrappling { get { return isGrappling; } }
    private bool isSprinting;                  // [AJOUT]
    private float currentMoveSpeed;            // [AJOUT] vitesse lissée (marche / sprint / accroupi)

    // [AJOUT] Endurance
    private float stamina;
    private float regenTimer = 0f;             // temps écoulé depuis la fin du sprint
    private bool isExhausted = false;          // vrai après avoir vidé la barre
    private float barAlpha = 0f;               // la barre apparaît/disparaît en fondu

    // [AJOUT] Immobile ou en mouvement (ZQSD ou tags du regard), et souffle lissé
    private Vector3 lastPosition;
    private bool isStandingStill = true;
    private float breathFatigue = 0f;          // 0 = souffle calme, 1 = haletant

    // [AJOUT] accroupissement demandé par un tag (Crouch / StableCrouch d'ObjectInteraction)
    private bool tagCrouchRequested;

    private float originalHeight;
    private Vector3 originalCenter;            // [AJOUT] centre d'origine de la capsule
    private Transform cameraTransform;
    private bool cameraIsChild;                // [AJOUT] la caméra ne bouge que si elle est enfant du joueur
    private Vector3 standingCameraLocalPos;    // [MODIFIÉ] hauteur debout = position réelle de ta caméra au lancement
    private Coroutine crouchRoutine;

    // [AJOUT] Infos lisibles par les autres scripts (ObjectInteraction)
    public bool IsGrounded { get { return isGrounded; } }
    public bool IsCrouching { get { return isCrouching; } }
    public float VerticalVelocity { get { return velocity.y; } }
    public bool IsSprinting { get { return isSprinting; } } // [AJOUT]
    public float Stamina01 { get { return maxStamina > 0f ? stamina / maxStamina : 0f; } } // [AJOUT] 0 à 1
    public bool IsExhausted { get { return isExhausted; } } // [AJOUT]

    // [AJOUT] Fatigue de 0 à 1 : monte quand l'endurance passe sous 35 %, 1 = à bout de souffle
    // (utilisée par HeadBob, FPSHands et DynamicFOV pour l'essoufflement)
    // [MODIFIÉ] renvoie le souffle LISSÉ : monte vite, redescend progressivement (plus vite immobile)
    public float Fatigue01 { get { return breathFatigue; } }

    // [AJOUT] vrai si le joueur ne bouge pas (ni au clavier, ni par les tags)
    public bool IsStandingStill { get { return isStandingStill; } }

    // Fatigue "brute" d'après l'endurance : monte sous 35 %, 1 = à bout de souffle
    private float RawFatigue()
    {
        if (isExhausted) return 1f;
        return Mathf.Clamp01((0.35f - Stamina01) / 0.35f);
    }

    void Start()
    {
        characterController = GetComponent<CharacterController>();
        if (characterController == null)
        {
            Debug.LogError("CharacterController non trouvé sur " + gameObject.name);
            return;
        }

        originalHeight = characterController.height;
        originalCenter = characterController.center;
        CreateGrappleLine(); // [AJOUT]
        currentMoveSpeed = moveSpeed; // [AJOUT]
        lastPosition = transform.position; // [AJOUT]
        stamina = maxStamina;         // [AJOUT] endurance pleine au départ

        // [MODIFIÉ] on vérifie la caméra AVANT de lire sa position (évite un crash si elle manque)
        if (Camera.main == null)
        {
            Debug.LogError("Aucune caméra principale trouvée !");
        }
        else
        {
            cameraTransform = Camera.main.transform;
            cameraIsChild = cameraTransform.IsChildOf(transform);
            standingCameraLocalPos = cameraTransform.localPosition;
        }
    }

    void Update()
    {
        if (characterController == null || !characterController.enabled) return;

        // [MODIFIÉ] temps du joueur : pas affecté par SlowTime / FastTime / perks
        float dt = ObjectInteraction.PlayerDeltaTime();

        // [AJOUT] immobile ou non, d'après le déplacement réel depuis la frame précédente
        Vector3 moved = transform.position - lastPosition;
        lastPosition = transform.position;
        moved.y = 0f;
        isStandingStill = dt <= 0f || (moved.magnitude / dt) < standingSpeedThreshold;

        CheckGrounded();
        DetectLanding(dt); // [AJOUT]

        // [AJOUT] pendant le grappin, le joueur est tiré vers le point : ni gravité ni ZQSD
        if (isGrappling)
        {
            UpdateGrapple(dt);
            return;
        }

        // [MODIFIÉ] on ne colle au sol que si on descend : sinon le saut était annulé dès la frame suivante
        if (isGrounded && velocity.y < 0f)
        {
            airJumpsUsed = 0; // [AJOUT] double saut rechargé au sol
            velocity.y = -2f;
            isJumping = false;
        }

        HandleCrouch();
        HandleJump();

        velocity.y += CurrentGravity * dt; // [MODIFIÉ]

        // [MODIFIÉ] un seul Move par frame : déplacement ZQSD + gravité
        // [MODIFIÉ] vitesse lissée : accroupi, marche ou sprint
        Vector3 input = ReadMoveInput();
        UpdateSprint(input);
        UpdateStamina(dt); // [AJOUT]
        float targetSpeed = isCrouching ? crouchSpeed : (isSprinting ? sprintSpeed : moveSpeed);
        if (perkSpeed) targetSpeed *= speedPerkMultiplier; // [AJOUT] PerkSpeed
        // [AJOUT] petit ralentissement juste après une grosse chute
        if (landingSlowTimer > 0f) targetSpeed *= 1f - landingSlowAmount * (landingSlowTimer / Mathf.Max(landingRecoveryTime, 0.01f));
        // [AJOUT] essoufflé = plus lent ; la vitesse revient progressivement avec le souffle
        targetSpeed *= Mathf.Lerp(1f, exhaustedSpeedMultiplier, breathFatigue);
        currentMoveSpeed = Mathf.MoveTowards(currentMoveSpeed, targetSpeed, speedChangeRate * dt);
        Vector3 move = input * currentMoveSpeed;

        // [AJOUT] élan du grappin : s'épuise lentement en l'air, vite au sol, et s'arrête contre un mur
        airMomentum = Vector3.MoveTowards(airMomentum, Vector3.zero, (isGrounded ? groundMomentumDrag : airMomentumDrag) * dt);
        CollisionFlags flags = characterController.Move((move + airMomentum + Vector3.up * velocity.y) * dt);
        if ((flags & CollisionFlags.Sides) != 0) airMomentum *= 0.3f;
    }

    void CheckGrounded()
    {
        // [MODIFIÉ] rayon lancé depuis le bas réel de la capsule (marche quel que soit le centre du CharacterController)
        Vector3 bottom = CapsuleBottom();
        bool rayHit = Physics.Raycast(bottom + Vector3.up * 0.1f, Vector3.down, 0.3f,
                                      Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        isGrounded = characterController.isGrounded || rayHit;

        if (logGroundState)
        {
            Debug.Log("isGrounded: " + isGrounded + " | isJumping: " + isJumping + " | Velocity Y: " + velocity.y);
        }
    }

    // [MODIFIÉ] ne fait plus que lire les touches (le Move est fait une seule fois dans Update)
    Vector3 ReadMoveInput()
    {
        Vector2 input = GameInput.Move; // [MODIFIÉ] nouvel Input System (ZQSD lissé comme avant)
        Vector3 move = transform.right * input.x + transform.forward * input.y;
        if (move.sqrMagnitude > 1f) move.Normalize(); // [AJOUT] pas plus rapide en diagonale
        return move;
    }

    // [AJOUT] Sprint : Shift gauche maintenu, pas accroupi, et en avançant si sprintOnlyForward
    void UpdateSprint(Vector3 input)
    {
        bool shiftHeld = GameInput.SprintHeld;
        bool moving = input.sqrMagnitude > 0.01f;
        bool forwardOk = !sprintOnlyForward || GameInput.Move.y > 0.1f;
        // [MODIFIÉ] pas de sprint à bout de souffle ni avec une barre vide
        isSprinting = shiftHeld && moving && forwardOk && !isCrouching && !isExhausted && stamina > 0f;
    }

    // [AJOUT] Endurance : se vide en sprint, se recharge après une courte pause
    void UpdateStamina(float dt)
    {
        if (isSprinting)
        {
            float drain = sprintStaminaDrain * (perkSpeed ? speedPerkStaminaFactor : 1f); // [MODIFIÉ] PerkSpeed
            stamina = Mathf.Max(stamina - drain * dt, 0f);
            regenTimer = 0f;
            if (stamina <= 0f)
            {
                isExhausted = true;   // à bout de souffle
                isSprinting = false;
            }
        }
        else
        {
            regenTimer += dt;
            if (regenTimer >= regenDelay)
            {
                // [MODIFIÉ] s'arrêter pour reprendre son souffle est bien plus efficace
                float regen = isStandingStill ? staminaRegenStanding : staminaRegenWalking;
                stamina = Mathf.Min(stamina + regen * dt, maxStamina);
            }
        }

        // On reprend son souffle : sprint de nouveau possible au-dessus du seuil
        if (isExhausted && stamina >= Mathf.Min(exhaustedThreshold, maxStamina))
        {
            isExhausted = false;
        }

        // [AJOUT] souffle : s'essouffle vite, se calme progressivement (plus vite immobile)
        float raw = RawFatigue();
        if (raw > breathFatigue)
        {
            breathFatigue = Mathf.MoveTowards(breathFatigue, raw, 2f * dt);
        }
        else
        {
            float recovery = isStandingStill ? breathRecoveryStanding : breathRecoveryWalking;
            breathFatigue = Mathf.MoveTowards(breathFatigue, raw, dt / Mathf.Max(recovery, 0.1f));
        }
    }

    // [MODIFIÉ] Barre d'endurance en bas à gauche : plus grande, orange, avec contour et titre
    private GUIStyle staminaLabelStyle;

    void OnGUI()
    {
        if (!showStaminaBar || maxStamina <= 0f) return;

        float targetAlpha = (stamina < maxStamina - 0.01f || isSprinting) ? 1f : 0f;
        barAlpha = Mathf.MoveTowards(barAlpha, targetAlpha, Time.unscaledDeltaTime * 2f);
        if (barAlpha <= 0f) return;

        if (staminaLabelStyle == null)
        {
            staminaLabelStyle = new GUIStyle(GUI.skin.label);
            staminaLabelStyle.fontSize = 13;
            staminaLabelStyle.fontStyle = FontStyle.Bold;
        }

        float width = 300f;
        float height = 16f;
        float x = 24f;
        float y = Screen.height - 40f;
        float fill = Mathf.Clamp01(stamina / maxStamina);

        // À bout de souffle : la barre pulse en rouge
        float pulse = isExhausted ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f)) : 1f;
        Color orange = new Color(1f, 0.55f, 0.1f);
        Color red = new Color(1f, 0.2f, 0.15f);
        Color fillColor = isExhausted ? red : orange;

        Color previous = GUI.color;

        // Titre
        GUI.color = new Color(fillColor.r, fillColor.g, fillColor.b, barAlpha);
        GUI.Label(new Rect(x, y - 20f, 360f, 20f), isExhausted ? "ENDURANCE - À BOUT DE SOUFFLE" : "ENDURANCE", staminaLabelStyle);

        // Contour clair
        GUI.color = new Color(1f, 1f, 1f, 0.35f * barAlpha);
        GUI.DrawTexture(new Rect(x - 2f, y - 2f, width + 4f, height + 4f), Texture2D.whiteTexture);

        // Fond sombre
        GUI.color = new Color(0f, 0f, 0f, 0.75f * barAlpha);
        GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);

        // Remplissage orange (rouge qui pulse à bout de souffle)
        GUI.color = new Color(fillColor.r, fillColor.g, fillColor.b, barAlpha * pulse);
        GUI.DrawTexture(new Rect(x, y, width * fill, height), Texture2D.whiteTexture);

        // Repère du seuil de reprise du sprint
        if (isExhausted)
        {
            float tx = x + width * Mathf.Clamp01(exhaustedThreshold / maxStamina);
            GUI.color = new Color(1f, 1f, 1f, 0.8f * barAlpha);
            GUI.DrawTexture(new Rect(tx - 1f, y - 3f, 2f, height + 6f), Texture2D.whiteTexture);
        }

        GUI.color = previous;
    }

    // [MODIFIÉ] Ctrl ET tags Crouch passent par ici : un seul système d'accroupissement
    void HandleCrouch()
    {
        bool wantCrouch = GameInput.CrouchHeld || tagCrouchRequested;

        if (wantCrouch && !isCrouching)
        {
            SetCrouched(true);
        }
        else if (!wantCrouch && isCrouching && CanStandUp())
        {
            SetCrouched(false); // se relève tout seul dès que rien ne bloque au-dessus
        }
    }

    void HandleJump()
    {
        if (!GameInput.JumpPressed || isCrouching) return;

        // [MODIFIÉ] au sol : saut normal ; en l'air : double saut si PerkDoubleJump est actif
        bool airJump = !isGrounded;
        if (airJump && (!perkDoubleJump || airJumpsUsed >= extraAirJumps)) return;

        // [MODIFIÉ] coût du saut : double saut gratuit par défaut, et 2x moins cher sous PerkSpeed
        float cost = jumpCost * (airJump ? airJumpCostFactor : 1f) * (perkSpeed ? speedPerkStaminaFactor : 1f);
        if (stamina < cost) return;
        if (airJump) airJumpsUsed++;

        stamina -= cost;
        if (cost > 0f) regenTimer = 0f;       // la recharge repart de zéro après un saut payant
        if (cost > 0f && stamina <= 0f)
        {
            stamina = 0f;
            isExhausted = true;
        }

        Jump(jumpForce);
    }

    // [AJOUT] --- Commandes utilisées par ObjectInteraction ---

    // Saut d'une hauteur donnée (en mètres) : Espace et tag StableJump
    public void Jump(float height)
    {
        // [MODIFIÉ] impulsion calculée avec la gravité normale : sous PerkLowGravity, on monte bien plus haut
        velocity.y = Mathf.Sqrt(Mathf.Max(height, 0f) * -2f * Mathf.Min(BaseGravity, -0.01f));
        isJumping = true;
    }

    // [AJOUT] Perks du joueur, appelé chaque frame par ObjectInteraction
    public void SetPlayerPerks(bool lowGravity, bool doubleJump, bool speed)
    {
        perkLowGravity = lowGravity;
        perkDoubleJump = doubleJump;
        perkSpeed = speed;
    }

    // Annule la vitesse verticale (après Teleport ou PastEcho)
    // [AJOUT] --- Grappin ---
    public void StartGrapple(Vector3 point)
    {
        isGrappling = true;
        grapplePoint = point;
        grappleTimer = 0f;
        grappleStuckTimer = 0f;
        airJumpsUsed = 0;

        // [MODIFIÉ] départ en douceur : on garde la vitesse actuelle + une petite impulsion vers le point
        Vector3 center = transform.TransformPoint(characterController.center);
        Vector3 dir = (point - center).normalized;
        grappleVelocity = airMomentum + Vector3.up * Mathf.Max(velocity.y, 0f) + dir * 4f;
        velocity.y = 0f;
        airMomentum = Vector3.zero;
    }

    void UpdateGrapple(float dt)
    {
        grappleTimer += dt;

        Vector3 center = transform.TransformPoint(characterController.center);
        Vector3 toPoint = grapplePoint - center;
        float distance = toPoint.magnitude;

        // Arrivé, trop long, ou Espace pour lâcher : petit bond pour se hisser
        if (distance <= grappleStopDistance || grappleTimer > grappleMaxTime || GameInput.JumpPressed)
        {
            EndGrapple(true);
            return;
        }

        // [MODIFIÉ] physique du câble : accélération vers le point + gravité partielle (trajectoire en arc)
        Vector3 dir = toPoint / distance;
        grappleVelocity += dir * grapplePull * dt;
        grappleVelocity.y += BaseGravity * grappleGravity * dt;

        // Le câble corrige peu à peu les écarts sur les côtés (pas d'orbite autour du point)
        Vector3 along = dir * Vector3.Dot(grappleVelocity, dir);
        Vector3 lateral = grappleVelocity - along;
        grappleVelocity = along + lateral * Mathf.Clamp01(1f - 3f * dt);

        if (grappleVelocity.magnitude > grappleMaxSpeed) grappleVelocity = grappleVelocity.normalized * grappleMaxSpeed;

        Vector3 step = grappleVelocity * dt;
        Vector3 before = transform.position;
        characterController.Move(step);

        // Bloqué par un obstacle : on lâche
        float moved = (transform.position - before).magnitude;
        grappleStuckTimer = moved < step.magnitude * 0.2f ? grappleStuckTimer + dt : 0f;
        if (grappleStuckTimer > 0.15f)
        {
            EndGrapple(true);
            return;
        }

        UpdateGrappleLine();
    }

    void EndGrapple(bool hop)
    {
        isGrappling = false;

        // [MODIFIÉ] on garde une partie de l'élan : le joueur est projeté au lieu de s'arrêter net
        Vector3 keep = grappleVelocity * grappleKeepMomentum;
        airMomentum = new Vector3(keep.x, 0f, keep.z);
        float hopVelocity = hop ? Mathf.Sqrt(Mathf.Max(grappleEndHop, 0f) * -2f * Mathf.Min(BaseGravity, -0.01f)) : 0f;
        velocity.y = Mathf.Max(keep.y, hopVelocity);
        grappleVelocity = Vector3.zero;
        if (grappleLine != null) grappleLine.enabled = false;
    }

    void CreateGrappleLine()
    {
        if (!showGrappleLine) return;

        GameObject go = new GameObject("Grappin (câble)");
        go.transform.SetParent(transform, false);
        grappleLine = go.AddComponent<LineRenderer>();
        grappleLine.positionCount = 2;
        grappleLine.startWidth = 0.025f;
        grappleLine.endWidth = 0.015f;
        grappleLine.useWorldSpace = true;
        grappleLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        grappleLine.material = new Material(shader);
        grappleLine.startColor = grappleLineColor;
        grappleLine.endColor = grappleLineColor;
        grappleLine.enabled = false;
    }

    void UpdateGrappleLine()
    {
        if (grappleLine == null) return;
        // Le câble part du bas droit de la vue (comme depuis la main) jusqu'au point
        Vector3 start = cameraTransform != null
            ? cameraTransform.position + cameraTransform.right * 0.2f - cameraTransform.up * 0.25f + cameraTransform.forward * 0.3f
            : transform.position;
        grappleLine.SetPosition(0, start);
        grappleLine.SetPosition(1, grapplePoint);
        grappleLine.enabled = true;
    }

    void OnDisable()
    {
        if (grappleLine != null) grappleLine.enabled = false;
    }

    // [AJOUT] Détecte le moment où l'on touche le sol et calcule la force du choc
    void DetectLanding(float dt)
    {
        if (landingSlowTimer > 0f) landingSlowTimer = Mathf.Max(landingSlowTimer - dt, 0f);

        if (!isGrounded || isGrappling)
        {
            lowestAirVelocity = Mathf.Min(lowestAirVelocity, velocity.y);
        }
        else if (!wasGrounded)
        {
            float fallSpeed = -Mathf.Min(lowestAirVelocity, velocity.y);
            float impact = Mathf.Clamp01((fallSpeed - landingMinFallSpeed) / Mathf.Max(landingMaxFallSpeed - landingMinFallSpeed, 0.01f));
            if (impact > 0f)
            {
                LandingImpact = impact;
                LandingCount++;
                landingSlowAmount = landingSlowdown * impact;
                landingSlowTimer = landingRecoveryTime;
            }
            lowestAirVelocity = 0f;
        }

        wasGrounded = isGrounded && !isGrappling;
    }

    public void ResetVerticalVelocity()
    {
        lowestAirVelocity = 0f; // [AJOUT] pas de faux atterrissage après Teleport / PastEcho
        wasGrounded = true;
        if (isGrappling) EndGrapple(false); // [AJOUT] Teleport / PastEcho annulent le grappin
        airMomentum = Vector3.zero;         // [AJOUT] pas d'élan après une téléportation ou un rembobinage
        velocity.y = 0f;
        isJumping = false;
    }

    // Accroupissement demandé par un tag (Crouch / StableCrouch)
    public void SetTagCrouch(bool crouch)
    {
        tagCrouchRequested = crouch;
    }

    // --- Accroupissement ---

    void SetCrouched(bool crouch)
    {
        isCrouching = crouch;
        if (crouchRoutine != null) StopCoroutine(crouchRoutine);
        crouchRoutine = StartCoroutine(SmoothCrouchTransition(crouch ? crouchHeight : originalHeight));
    }

    // [MODIFIÉ] les pieds restent au sol : le centre est recalculé pour que seul le haut de la capsule bouge
    IEnumerator SmoothCrouchTransition(float targetHeight)
    {
        float startHeight = characterController.height;
        float startCamY = cameraTransform != null ? cameraTransform.localPosition.y : 0f;
        float targetCamY = standingCameraLocalPos.y - (originalHeight - targetHeight);
        float duration = Mathf.Max(crouchTransitionDuration, 0.01f);
        float time = 0f;

        while (time < duration)
        {
            time += ObjectInteraction.PlayerDeltaTime();
            float k = Mathf.Clamp01(time / duration);
            ApplyHeight(Mathf.Lerp(startHeight, targetHeight, k));
            MoveCamera(Mathf.Lerp(startCamY, targetCamY, k));
            yield return null;
        }

        ApplyHeight(targetHeight);
        MoveCamera(targetCamY);
        crouchRoutine = null;
    }

    void ApplyHeight(float h)
    {
        characterController.height = h;
        characterController.center = new Vector3(
            originalCenter.x,
            originalCenter.y - (originalHeight - h) * 0.5f,
            originalCenter.z);
    }

    void MoveCamera(float localY)
    {
        if (cameraTransform == null || !cameraIsChild) return;
        Vector3 p = cameraTransform.localPosition;      // [MODIFIÉ] garde X et Z de ta caméra
        cameraTransform.localPosition = new Vector3(p.x, localY, p.z);
    }

    // [MODIFIÉ] vérifie la place au-dessus de la tête depuis le haut réel de la capsule
    bool CanStandUp()
    {
        float scaleY = transform.lossyScale.y;
        Vector3 origin = CapsuleBottom() + Vector3.up * (characterController.height * scaleY - 0.05f);
        float distance = (originalHeight - characterController.height) * scaleY + 0.1f;
        if (distance <= 0.1f) return true;
        return !Physics.Raycast(origin, Vector3.up, distance,
                                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    // [AJOUT] bas de la capsule dans le monde
    Vector3 CapsuleBottom()
    {
        float scaleY = transform.lossyScale.y;
        Vector3 center = transform.TransformPoint(characterController.center);
        return center - Vector3.up * (characterController.height * 0.5f * scaleY);
    }

    void OnDrawGizmos()
    {
        if (characterController == null)
        {
            characterController = GetComponent<CharacterController>();
            if (characterController == null) return;
        }

        Gizmos.color = Color.red;
        Vector3 bottom = CapsuleBottom();
        Gizmos.DrawLine(bottom + Vector3.up * 0.1f, bottom + Vector3.down * 0.2f);
    }
}