using UnityEngine;

// DynamicFOV : le champ de vision s'élargit en sprint (sensation de vitesse)
// et se resserre légèrement quand le joueur est à bout de souffle (vision qui se rétrécit).
// À placer sur la MAIN CAMERA. Ne touche qu'au Field of View de la caméra.
public class DynamicFOV : MonoBehaviour
{
    [Header("Sprint")]
    [SerializeField] private float sprintFovBoost = 8f;      // degrés ajoutés en sprint
    [SerializeField] private float sprintBlendSpeed = 6f;    // vitesse d'ouverture / retour

    [Header("Grappin")]
    [SerializeField] private float grappleFovBoost = 12f;    // [AJOUT] la vision s'élargit pendant la traction
    [SerializeField] private float grappleBlendSpeed = 8f;

    [Header("Essoufflement")]
    [SerializeField] private float tiredFovReduction = 3f;   // degrés retirés à bout de souffle
    [SerializeField] private float tiredBlendSpeed = 2f;

    private Camera cam;
    private PlayerMovement playerMovement;
    private float baseFov;
    private float sprintAmount;   // 0 -> 1
    private float tiredAmount;    // 0 -> 1
    private float grappleAmount;  // [AJOUT] 0 -> 1

    private void Start()
    {
        cam = GetComponent<Camera>();
        playerMovement = GetComponentInParent<PlayerMovement>();

        if (cam == null)
        {
            Debug.LogWarning("DynamicFOV : à placer sur un objet qui a une Camera.");
            enabled = false;
            return;
        }

        baseFov = cam.fieldOfView; // ton FOV actuel reste la référence
    }

    private void LateUpdate()
    {
        float dt = ObjectInteraction.PlayerDeltaTime(); // pas affecté par SlowTime / FastTime
        if (dt <= 0f) return;

        bool sprinting = playerMovement != null && playerMovement.IsSprinting;
        float fatigue = playerMovement != null ? playerMovement.Fatigue01 : 0f;

        sprintAmount = Mathf.Lerp(sprintAmount, sprinting ? 1f : 0f, 1f - Mathf.Exp(-sprintBlendSpeed * dt));
        tiredAmount = Mathf.Lerp(tiredAmount, fatigue, 1f - Mathf.Exp(-tiredBlendSpeed * dt));
        bool grappling = playerMovement != null && playerMovement.IsGrappling;
        grappleAmount = Mathf.Lerp(grappleAmount, grappling ? 1f : 0f, 1f - Mathf.Exp(-grappleBlendSpeed * dt));

        // [MODIFIÉ] le sprint et le grappin ne s'additionnent pas : on garde le plus fort
        float speedBoost = Mathf.Max(sprintFovBoost * sprintAmount, grappleFovBoost * grappleAmount);
        cam.fieldOfView = baseFov + speedBoost - tiredFovReduction * tiredAmount;
    }

    // Si le script est désactivé, la caméra retrouve son FOV d'origine
    private void OnDisable()
    {
        if (cam != null && baseFov > 0f) cam.fieldOfView = baseFov;
    }
}