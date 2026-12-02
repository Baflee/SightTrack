using UnityEngine;

// CameraController : regard à la souris (simulation du gaze tracking).
// Sensibilité réglable en jeu (pavé numérique + / -) et SAUVEGARDÉE d'une partie à l'autre.
public class CameraController : MonoBehaviour
{
    [SerializeField] private string mouseXInputName = "Mouse X"; // Axe horizontal de la souris
    [SerializeField] private string mouseYInputName = "Mouse Y"; // Axe vertical de la souris

    // [MODIFIÉ] Sensibilité en degrés par unité de souris (plus de Time.deltaTime : même vitesse à tous les FPS).
    // Champ renommé pour que Unity prenne cette nouvelle valeur au lieu de l'ancienne (100).
    [Header("Sensibilité")]
    [SerializeField] private float lookSensitivity = 2f;
    [SerializeField] private float sensitivityStep = 0.25f;     // [AJOUT] pas de réglage avec + / -
    [SerializeField] private float minSensitivity = 0.25f;
    [SerializeField] private float maxSensitivity = 10f;

    [Header("Confort")]
    [SerializeField] private bool invertY = false;              // [AJOUT] inverser l'axe vertical
    [Range(0f, 0.9f)]
    [SerializeField] private float smoothing = 0f;              // [AJOUT] 0 = brut, 0.5 = doux

    private const string SensitivityKey = "Sightrack_LookSensitivity"; // [AJOUT] clé de sauvegarde

    private float xAxisClamp = 0f; // Limite de rotation verticale (haut/bas)
    private Vector2 smoothedDelta;
    private float sensitivityMessageUntil = -1f;

    private void Awake()
    {
        // [AJOUT] reprend la sensibilité sauvegardée la dernière fois
        if (PlayerPrefs.HasKey(SensitivityKey))
        {
            lookSensitivity = PlayerPrefs.GetFloat(SensitivityKey);
        }

        // [AJOUT] repart de l'inclinaison actuelle de la caméra (pas de saut au lancement)
        float pitch = transform.localEulerAngles.x;
        xAxisClamp = pitch > 180f ? pitch - 360f : pitch;

        LockCursor();
    }

    private void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked; // Verrouille le curseur au centre de l'écran
        Cursor.visible = false;
    }

    private void Update()
    {
        HandleCursorLock();
        HandleSensitivityKeys();

        // [AJOUT] pas de rotation quand le curseur est libéré (Échap)
        if (Cursor.lockState != CursorLockMode.Locked) return;

        CameraRotation();
    }

    // [AJOUT] Échap libère la souris, un clic la reverrouille
    private void HandleCursorLock()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else if (Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0))
        {
            LockCursor();
        }
    }

    // [AJOUT] Pavé numérique + / - : règle la sensibilité et la sauvegarde
    private void HandleSensitivityKeys()
    {
        float change = 0f;
        if (Input.GetKeyDown(KeyCode.KeypadPlus)) change = sensitivityStep;
        if (Input.GetKeyDown(KeyCode.KeypadMinus)) change = -sensitivityStep;
        if (change == 0f) return;

        lookSensitivity = Mathf.Clamp(lookSensitivity + change, minSensitivity, maxSensitivity);
        PlayerPrefs.SetFloat(SensitivityKey, lookSensitivity);
        PlayerPrefs.Save();
        sensitivityMessageUntil = Time.unscaledTime + 1.5f;
    }

    private void CameraRotation()
    {
        // [MODIFIÉ] la souris donne déjà un déplacement par frame : pas de Time.deltaTime
        // (c'est ce qui rendait la souris lente et dépendante des FPS, de SlowTime et de FastTime)
        Vector2 rawDelta = new Vector2(Input.GetAxis(mouseXInputName), Input.GetAxis(mouseYInputName)) * lookSensitivity;

        // [AJOUT] lissage optionnel
        smoothedDelta = Vector2.Lerp(rawDelta, smoothedDelta, smoothing);

        float mouseX = smoothedDelta.x;
        float mouseY = invertY ? -smoothedDelta.y : smoothedDelta.y;

        // Rotation verticale (haut/bas) limitée
        xAxisClamp -= mouseY;
        xAxisClamp = Mathf.Clamp(xAxisClamp, -90f, 90f);
        transform.localRotation = Quaternion.Euler(xAxisClamp, 0f, 0f);

        // Rotation horizontale (gauche/droite) du joueur
        if (transform.parent != null)
        {
            transform.parent.Rotate(Vector3.up * mouseX);
        }
    }

    // [AJOUT] Affiche la nouvelle sensibilité quelques instants après un réglage
    private void OnGUI()
    {
        if (Time.unscaledTime > sensitivityMessageUntil) return;
        GUI.Label(new Rect(Screen.width / 2f - 120f, Screen.height - 60f, 240f, 30f),
                  "Sensibilité souris : " + lookSensitivity.ToString("0.00"));
    }
}