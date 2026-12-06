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
    [SerializeField] private float staminaDrain = 20f;          // perte par seconde en sprint (100 / 20 = 5 s de sprint)
    [SerializeField] private float staminaRegen = 15f;          // regain par seconde au repos
    [SerializeField] private float regenDelay = 1f;             // pause avant que la recharge commence (secondes)
    [SerializeField] private float exhaustedThreshold = 30f;    // à bout de souffle : sprint bloqué jusqu'à ce niveau
    [SerializeField] private float jumpStaminaCost = 15f;       // [AJOUT] coût d'un saut (Espace) ; pas de saut si pas assez
    [SerializeField] private bool showStaminaBar = true;        // barre en bas à gauche de l'écran

    [Header("Saut (Espace) et gravité")]
    public float jumpForce = 5f;      // hauteur du saut en mètres
    // [MODIFIÉ] Gravité du joueur = gravité du projet (Edit > Project Settings > Physics > Gravity),
    // la même que celle des objets physiques : une seule source, aucun conflit.
    [SerializeField] private bool useProjectGravity = true;
    [SerializeField] private float gravityMultiplier = 1f;  // 1 = même gravité que les objets ; 1.5 = joueur plus "lourd"
    public float gravity = -9.81f;    // utilisée seulement si useProjectGravity est décoché

    // [AJOUT] gravité réellement appliquée au joueur
    public float CurrentGravity
    {
        get { return useProjectGravity ? Physics.gravity.y * gravityMultiplier : gravity; }
    }

    [Header("Accroupi (Ctrl)")]
    public float crouchHeight = 1f;
    [SerializeField] private float crouchTransitionDuration = 0.2f; // [AJOUT] durée de la transition (secondes)

    [Header("Debug")]
    [SerializeField] private bool logGroundState = false; // [MODIFIÉ] le log à chaque frame est maintenant désactivé par défaut

    private CharacterController characterController;
    private Vector3 velocity;
    private bool isGrounded;
    private bool isCrouching;
    private bool isJumping;
    private bool isSprinting;                  // [AJOUT]
    private float currentMoveSpeed;            // [AJOUT] vitesse lissée (marche / sprint / accroupi)

    // [AJOUT] Endurance
    private float stamina;
    private float regenTimer = 0f;             // temps écoulé depuis la fin du sprint
    private bool isExhausted = false;          // vrai après avoir vidé la barre
    private float barAlpha = 0f;               // la barre apparaît/disparaît en fondu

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
        currentMoveSpeed = moveSpeed; // [AJOUT]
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

        CheckGrounded();
        // [MODIFIÉ] on ne colle au sol que si on descend : sinon le saut était annulé dès la frame suivante
        if (isGrounded && velocity.y < 0f)
        {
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
        currentMoveSpeed = Mathf.MoveTowards(currentMoveSpeed, targetSpeed, speedChangeRate * dt);
        Vector3 move = input * currentMoveSpeed;
        characterController.Move((move + Vector3.up * velocity.y) * dt);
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
        Vector3 move = transform.right * Input.GetAxis("Horizontal") + transform.forward * Input.GetAxis("Vertical");
        if (move.sqrMagnitude > 1f) move.Normalize(); // [AJOUT] pas plus rapide en diagonale
        return move;
    }

    // [AJOUT] Sprint : Shift gauche maintenu, pas accroupi, et en avançant si sprintOnlyForward
    void UpdateSprint(Vector3 input)
    {
        bool shiftHeld = Input.GetKey(KeyCode.LeftShift);
        bool moving = input.sqrMagnitude > 0.01f;
        bool forwardOk = !sprintOnlyForward || Input.GetAxis("Vertical") > 0.1f;
        // [MODIFIÉ] pas de sprint à bout de souffle ni avec une barre vide
        isSprinting = shiftHeld && moving && forwardOk && !isCrouching && !isExhausted && stamina > 0f;
    }

    // [AJOUT] Endurance : se vide en sprint, se recharge après une courte pause
    void UpdateStamina(float dt)
    {
        if (isSprinting)
        {
            stamina = Mathf.Max(stamina - staminaDrain * dt, 0f);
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
                stamina = Mathf.Min(stamina + staminaRegen * dt, maxStamina);
            }
        }

        // On reprend son souffle : sprint de nouveau possible au-dessus du seuil
        if (isExhausted && stamina >= Mathf.Min(exhaustedThreshold, maxStamina))
        {
            isExhausted = false;
        }
    }

    // [AJOUT] Barre d'endurance en bas à gauche (visible seulement quand elle n'est pas pleine)
    void OnGUI()
    {
        if (!showStaminaBar || maxStamina <= 0f) return;

        float targetAlpha = (stamina < maxStamina - 0.01f || isSprinting) ? 1f : 0f;
        barAlpha = Mathf.MoveTowards(barAlpha, targetAlpha, Time.unscaledDeltaTime * 3f);
        if (barAlpha <= 0f) return;

        float width = 240f;
        float height = 10f;
        float x = 24f;                    // [MODIFIÉ] en bas à gauche
        float y = Screen.height - 34f;
        float fill = Mathf.Clamp01(stamina / maxStamina);

        Color previous = GUI.color;

        // Fond
        GUI.color = new Color(0f, 0f, 0f, 0.5f * barAlpha);
        GUI.DrawTexture(new Rect(x - 2f, y - 2f, width + 4f, height + 4f), Texture2D.whiteTexture);

        // Remplissage : blanc normal, rouge à bout de souffle
        GUI.color = isExhausted ? new Color(1f, 0.35f, 0.35f, barAlpha) : new Color(1f, 1f, 1f, 0.85f * barAlpha);
        GUI.DrawTexture(new Rect(x, y, width * fill, height), Texture2D.whiteTexture);

        GUI.color = previous;
    }

    // [MODIFIÉ] Ctrl ET tags Crouch passent par ici : un seul système d'accroupissement
    void HandleCrouch()
    {
        bool wantCrouch = Input.GetKey(KeyCode.LeftControl) || tagCrouchRequested;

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
        if (isGrounded && Input.GetKeyDown(KeyCode.Space) && !isCrouching)
        {
            // [AJOUT] le saut coûte de l'endurance : impossible si la réserve est trop basse
            if (stamina < jumpStaminaCost) return;

            stamina -= jumpStaminaCost;
            regenTimer = 0f;                      // la recharge repart de zéro après un saut
            if (stamina <= 0f)
            {
                stamina = 0f;
                isExhausted = true;
            }

            Jump(jumpForce);
        }
    }

    // [AJOUT] --- Commandes utilisées par ObjectInteraction ---

    // Saut d'une hauteur donnée (en mètres) : Espace et tag StableJump
    public void Jump(float height)
    {
        velocity.y = Mathf.Sqrt(Mathf.Max(height, 0f) * -2f * Mathf.Min(CurrentGravity, -0.01f)); // [MODIFIÉ]
        isJumping = true;
    }

    // Annule la vitesse verticale (après Teleport ou PastEcho)
    public void ResetVerticalVelocity()
    {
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