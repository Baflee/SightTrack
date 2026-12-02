using UnityEngine;
using System.Collections;

// PlayerMovement : contrôles clavier du joueur (ZQSD, Espace, Ctrl) + SEULE gravité du joueur.
// ObjectInteraction (tags du regard) s'appuie dessus pour le saut, l'accroupissement et le sol.
public class PlayerMovement : MonoBehaviour
{
    [Header("Déplacement (ZQSD)")]
    public float moveSpeed = 5f;
    public float crouchSpeed = 2.5f;

    [Header("Saut (Espace) et gravité")]
    public float jumpForce = 5f;      // hauteur du saut en mètres
    public float gravity = -9.81f;    // [MODIFIÉ] c'est désormais la seule gravité appliquée au joueur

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

        velocity.y += gravity * dt;

        // [MODIFIÉ] un seul Move par frame : déplacement ZQSD + gravité
        Vector3 move = ReadMoveInput() * (isCrouching ? crouchSpeed : moveSpeed);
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
            Jump(jumpForce);
        }
    }

    // [AJOUT] --- Commandes utilisées par ObjectInteraction ---

    // Saut d'une hauteur donnée (en mètres) : Espace et tag StableJump
    public void Jump(float height)
    {
        velocity.y = Mathf.Sqrt(Mathf.Max(height, 0f) * -2f * gravity);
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