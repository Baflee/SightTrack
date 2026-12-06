using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public class ObjectInteraction : MonoBehaviour
{
    [Header("Références")]
    public Transform player;

    [Header("Raycast & Interactions")]
    public float raycastRange = 10f;
    public float minimumDistance = 2f;
    public int rewindFrames = 1000;
    // [SUPPRIMÉ] teleportOffset (utilisé uniquement par le tag Jump)

    [Header("Lissage Mouvement")]
    [SerializeField] private float maxForwardSpeed = 6f;
    [SerializeField] private float maxBackwardSpeed = 15f;
    [SerializeField] private float accel = 14f;
    [SerializeField] private float decel = 18f;

    // [SUPPRIMÉ] Header "Téléportation Lissée" + teleportDuration (utilisés uniquement par le tag Jump)

    // [AJOUT] Réglages du tag "Teleport"
    [Header("Téléportation Directe (tag Teleport)")]
    [SerializeField] private float teleportCooldown = 0.3f;        // délai minimum entre deux TP
    [SerializeField] private float teleportLandingMargin = 0.05f;  // petit espace au-dessus du sol à l'arrivée
    [SerializeField] private float teleportFrontDistance = 0.5f;   // écart entre le joueur et la face de l'entité

    // [AJOUT] Scripts à mettre en pause pendant PastEcho (glisse ici ton script de souris/caméra si besoin)
    [Header("Pause pendant PastEcho")]
    [SerializeField] private Behaviour[] extraPauseDuringRewind;

    // [AJOUT] Réglages des tags SlowTime / FastTime
    [Header("Temps (tags SlowTime / FastTime)")]
    [SerializeField] private float slowTimeScale = 0.3f;      // vitesse du monde pendant SlowTime (0.3 = 30 %)
    // [SUPPRIMÉ] slowTimeDuration : SlowTime n'agit plus que tant qu'on regarde l'entité
    // [MODIFIÉ] x2 -> x4 (champ renommé pour que Unity prenne la nouvelle valeur au lieu de l'ancienne sauvegardée)
    [SerializeField] private float fastTimeSpeed = 4f;        // vitesse du monde pendant FastTime (4 = x4), joueur non affecté

    // [AJOUT] Réglages des tags SlowTimePerk / FastTimePerk (effet qui dure, même sans regarder)
    [Header("Temps Perk (tags SlowTimePerk / FastTimePerk)")]
    [SerializeField] private float slowPerkScale = 0.3f;   // vitesse du monde pendant SlowTimePerk (0.3 = 30 %)
    // [MODIFIÉ] x2 -> x4 (champ renommé pour la même raison)
    [SerializeField] private float fastPerkSpeed = 4f;     // vitesse du monde pendant FastTimePerk (4 = x4)
    [SerializeField] private float perkDuration = 20f;     // durée d'un perk en secondes réelles
    // [AJOUT] Tags SlowTimePerkConsume / FastTimePerkConsume : même effet, mais le bloc disparaît quand on le regarde
    [SerializeField] private float consumeVanishDuration = 0.2f; // le bloc rétrécit puis disparaît (secondes)

    // [MODIFIÉ] Pouvoir télékinétique : les blocs PerkAttract / PerkRepel (et leurs versions Consume)
    // donnent au joueur, pendant 20 s, le pouvoir d'attirer / repousser les objets tagués "Movable" qu'il regarde
    [Header("Pouvoir télékinétique (PerkAttract / PerkRepel -> objets Movable)")]
    [SerializeField] private float attractSpeed = 4f;          // vitesse de l'objet attiré (m/s)
    [SerializeField] private float repelSpeed = 6f;            // vitesse de l'objet repoussé (m/s)
    [SerializeField] private float attractStopDistance = 2.5f; // l'objet s'arrête à cette distance du joueur
    [SerializeField] private float forceResponsiveness = 10f;  // objets physiques : réactivité de la poussée
    // [AJOUT] Les objets "Movable" reçoivent automatiquement un Rigidbody au lancement :
    // gravité + vraies collisions (ils glissent, tombent, se décollent des murs)
    // [MODIFIÉ] champ renommé : réactivé même s'il avait été décoché
    [SerializeField] private bool movablePhysics = true;
    [SerializeField] private float movableMass = 5f;
    [SerializeField] private bool freezeMovableRotation = false; // coche pour qu'ils ne basculent pas

    // [MODIFIÉ] ImmunityPerk = tag STOP : annule instantanément les perks en cours.
    // Plus de durée ni de liste de tags bloqués : rien n'est bloqué pour la suite.

    // [MODIFIÉ] Panneau de test en haut à gauche : tag regardé + tous les effets actifs avec leurs timers
    [Header("Debug")]
    [SerializeField] private bool showTagHud = true;

    [Header("Rewind Fluide")]
    // [MODIFIÉ] rewindPlaybackSpeed remplacé par une durée totale : le rewind ne dépend plus des FPS
    [SerializeField] private float rewindDuration = 1.2f; // durée totale du rembobinage (secondes)

    [Header("Saut Stable")]
    [SerializeField] private float stableJumpForce = 10f;
    [SerializeField] private float jumpBuffer = 0.08f; // buffer de 80 ms

    private CharacterController characterController;
    private Transform camTransform;
    private PlayerMovement playerMovement; // [AJOUT] gère la seule gravité, le saut et l'accroupissement du joueur

    // Physique/move
    private Vector3 velocity; // uniquement Y ici; l’horizontal est géré par currentSpeed
    private bool isGrounded;

    // États
    private bool isCrouching;
    private bool isStableCrouching;
    private bool hasStableJumped;
    private bool isRewinding;

    // Lissage vitesses
    private float currentSpeed = 0f;   // m/s (négatif = recul)
    private float targetSpeed = 0f;    // m/s

    // Coroutines
    private Coroutine standUpCoroutine;

    // Crouch data
    private float originalHeight;

    // Historique pour rewind
    private readonly List<Vector3> positionHistory = new List<Vector3>();
    private readonly List<Quaternion> rotationHistory = new List<Quaternion>();

    // Jump buffer
    private float lastStableJumpRequest = -999f;

    // [AJOUT] Teleport : une seule TP par regard + cooldown
    private Collider teleportLockCollider;
    private float nextTeleportTime = 0f;

    // [AJOUT] PastEcho : un seul rewind par regard (pas d'enchaînement en boucle)
    private bool pastEchoLocked = false;

    // [AJOUT] Scripts "PlayerMovement" trouvés sur le joueur : mis en pause pendant le rewind
    private readonly List<Behaviour> pausedDuringRewind = new List<Behaviour>();

    // [AJOUT] État du temps
    private float baseFixedDeltaTime;
    private bool lookingAtSlowTime = false;    // [MODIFIÉ] vrai seulement les frames où l'on regarde SlowTime

    // [AJOUT] État des perks de temps (un seul perk actif à la fois : le dernier déclenché)
    private float perkEndRealtime = -1f;       // fin du perk en cours (temps réel)
    private float activePerkScale = 1f;        // vitesse du monde du perk en cours
    // [SUPPRIMÉ] perkLockCollider : plus utile depuis que le timer reste bloqué tant qu'on regarde
    private bool lookingAtFastTime = false;    // vrai seulement les frames où l'on regarde FastTime
    private static bool playerTimeProtected = false; // [MODIFIÉ] vrai pendant SlowTime OU FastTime : le joueur garde sa vitesse
    private float playerTime = 0f;             // [AJOUT] horloge du joueur (jamais affectée par SlowTime / FastTime)

    // [AJOUT] Animators du joueur (mains, corps...) : passés en temps réel pendant SlowTime / FastTime
    private Animator[] playerAnimators = new Animator[0];
    private AnimatorUpdateMode[] playerAnimatorModes = new AnimatorUpdateMode[0];
    private bool playerAnimatorsUnscaled = false;

    // [AJOUT] Infos pour le panneau de test
    private string lookTagName = "";           // tag regardé ("" = rien)
    private float lookDistance = 0f;
    private bool lookTooClose = false;
    private float standUpTimeLeft = 0f;        // secondes avant de se relever (Crouch / StableCrouch)
    private float rewindProgress = 0f;         // 0 -> 1 pendant PastEcho
    private string activePerkName = "";        // SlowTimePerk / FastTimePerk en cours
    private float perkResetFlashUntil = -1f;   // message "perks annulés" d'ImmunityPerk

    // [AJOUT] Rotation de la caméra figée pendant le rewind
    private Quaternion lockedCamLocalRotation;

    // [AJOUT] Regard télékinétique : objet Movable déplacé cette frame (null = aucun)
    private Collider gazeMoveTarget;
    private float gazeMoveSign;                // -1 = attiré vers le joueur, +1 = repoussé

    // [AJOUT] Pouvoir télékinétique en cours (un seul à la fois : le dernier obtenu)
    private float gazePowerEndRealtime = -1f;
    private float gazePowerSign = 0f;          // -1 = attirer, +1 = repousser
    private string gazePowerName = "";

    private void Start()
    {
        if (player != null)
        {
            characterController = player.GetComponent<CharacterController>();
            if (characterController == null)
            {
                Debug.LogError("Le joueur n'a pas de CharacterController assigné !");
            }
            else
            {
                originalHeight = characterController.height;
            }

            // [AJOUT] PlayerMovement = seule gravité du joueur (plus de double gravité)
            playerMovement = player.GetComponent<PlayerMovement>();
            if (playerMovement == null)
            {
                Debug.LogWarning("PlayerMovement absent du joueur : ObjectInteraction applique sa propre gravité.");
            }

            // [AJOUT] Trouve PlayerMovement sur le joueur (par son nom, sans dépendre de son code)
            foreach (MonoBehaviour mb in player.root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null && mb != this && mb.GetType().Name == "PlayerMovement")
                {
                    pausedDuringRewind.Add(mb);
                }
            }
            if (pausedDuringRewind.Count == 0)
            {
                Debug.LogWarning("PlayerMovement introuvable sur le joueur : il ne sera pas mis en pause pendant PastEcho.");
            }
        }
        else
        {
            Debug.LogError("Aucun joueur assigné. Assignez le joueur manuellement dans l'inspecteur.");
        }

        if (Camera.main != null)
        {
            camTransform = Camera.main.transform;
        }
        else
        {
            Debug.LogError("Aucune caméra avec le tag MainCamera trouvée.");
        }

        SetupRewindPause(); // [AJOUT]
        SetupMovables();    // [AJOUT] gravité et collisions pour les objets Movable
        baseFixedDeltaTime = Time.fixedDeltaTime; // [AJOUT] pour restaurer la physique après SlowTime

        // [AJOUT] Animators du joueur, pour qu'ils ne soient pas affectés par SlowTime / FastTime
        if (player != null)
        {
            playerAnimators = player.root.GetComponentsInChildren<Animator>(true);
            playerAnimatorModes = new AnimatorUpdateMode[playerAnimators.Length];
            for (int i = 0; i < playerAnimators.Length; i++)
                playerAnimatorModes[i] = playerAnimators[i].updateMode;
        }
    }

    // [AJOUT] Trouve les scripts de souris/caméra à mettre en pause pendant PastEcho
    private void SetupRewindPause()
    {
        // Scripts glissés à la main dans l'Inspector
        if (extraPauseDuringRewind != null)
        {
            foreach (Behaviour extra in extraPauseDuringRewind)
            {
                if (extra != null && extra != this && !pausedDuringRewind.Contains(extra))
                    pausedDuringRewind.Add(extra);
            }
        }

        // Détection auto : scripts dont le nom contient "Look" ou "Mouse" (sur le joueur et la caméra)
        List<MonoBehaviour> candidates = new List<MonoBehaviour>();
        if (player != null) candidates.AddRange(player.root.GetComponentsInChildren<MonoBehaviour>(true));
        if (camTransform != null) candidates.AddRange(camTransform.GetComponentsInChildren<MonoBehaviour>(true));

        foreach (MonoBehaviour mb in candidates)
        {
            if (mb == null || mb == this || pausedDuringRewind.Contains(mb)) continue;
            string typeName = mb.GetType().Name.ToLower();
            // [MODIFIÉ] + ton script de souris "CameraController"
            if (typeName.Contains("look") || typeName.Contains("mouse") || typeName == "cameracontroller")
            {
                pausedDuringRewind.Add(mb);
            }
        }

        foreach (Behaviour paused in pausedDuringRewind)
        {
            Debug.Log("PastEcho mettra en pause : " + paused.GetType().Name + " (" + paused.gameObject.name + ")");
        }
    }

    // [AJOUT] Après tous les Update : pendant le rewind, la caméra ne peut pas tourner à la souris
    private void LateUpdate()
    {
        if (isRewinding && camTransform != null)
        {
            camTransform.localRotation = lockedCamLocalRotation;
        }
    }

    private void Update()
    {
        if (player == null || characterController == null) return;

        playerTime += PlayerDeltaTime(); // [AJOUT] horloge du joueur

        if (!isRewinding)
        {
            RecordHistory();
            ApplyGravity(); // ne fait qu'updater velocity.y (pas de Move ici)
        }

        lookingAtFastTime = false; // [AJOUT] remis à vrai par CheckObject si on regarde FastTime
        lookingAtSlowTime = false; // [MODIFIÉ] idem pour SlowTime
        gazeMoveTarget = null;     // [AJOUT] remis par CheckObject si on regarde PerkAttract / PerkRepel
        CheckObject(); // met à jour targetSpeed + déclenche interactions
        UpdateTimeScale(); // [AJOUT] applique SlowTime / FastTime
        MoveGazeTargetWithoutPhysics(); // [AJOUT] objets sans Rigidbody

        // Lissage accélération/décélération horizontale
        // [MODIFIÉ] PlayerDeltaTime() = Time.deltaTime en temps normal (comportement identique)
        float rate = Mathf.Abs(targetSpeed) > Mathf.Abs(currentSpeed) ? accel : decel;
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * PlayerDeltaTime());

        // Déplacement combiné (horizontal lissé + gravité)
        Vector3 fwd = PlanarForward();
        Vector3 horizontal = fwd * currentSpeed;
        // [MODIFIÉ] la gravité est appliquée par PlayerMovement s'il est présent
        Vector3 vertical = playerMovement != null ? Vector3.zero : new Vector3(0f, velocity.y, 0f);
        // [AJOUT] pas de Move quand le controller est coupé (pendant le rewind PastEcho)
        if (characterController.enabled)
        {
            characterController.Move((horizontal + vertical) * PlayerDeltaTime()); // [MODIFIÉ]
        }

        // Forcer le joueur à rester droit (pitch/roll = 0), on conserve l'angle Y.
        player.rotation = Quaternion.Euler(0f, player.rotation.eulerAngles.y, 0f);
    }

    private void CheckObject()
    {
        if (player == null || isRewinding || camTransform == null) return;

        // Par défaut, si aucun tag, on vise l'arrêt
        targetSpeed = 0f;
        lookTagName = "";       // [AJOUT] panneau de test
        lookTooClose = false;   // [AJOUT]

        if (Physics.Raycast(camTransform.position, camTransform.forward, out RaycastHit hit, raycastRange))
        {
            // [AJOUT] si on ne regarde plus une entité Teleport, on déverrouille la TP
            if (!hit.collider.CompareTag("Teleport")) teleportLockCollider = null;
            // [AJOUT] si on ne regarde plus un PastEcho, on déverrouille le rewind
            if (!hit.collider.CompareTag("PastEcho")) pastEchoLocked = false;

            float distanceToObject = Vector3.Distance(player.position, hit.point);

            // [AJOUT] panneau de test
            lookTagName = hit.collider.tag;
            lookDistance = distanceToObject;
            lookTooClose = distanceToObject < minimumDistance;

            if (distanceToObject < minimumDistance) return;

            if (!isRewinding)
            {
                // [MODIFIÉ] ImmunityPerk = STOP : annule tous les perks en cours, ne bloque rien pour la suite.
                // Les tags de déplacement ne sont pas concernés.
                if (hit.collider.CompareTag("ImmunityPerk"))
                {
                    ResetAllPerks();
                    return;
                }

                // [SUPPRIMÉ] branche du tag "Jump" (téléportation)
                // [AJOUT] Teleport : point A -> point B instantané, une fois par regard
                if (hit.collider.CompareTag("Teleport"))
                {
                    if (hit.collider != teleportLockCollider && playerTime >= nextTeleportTime)
                    {
                        teleportLockCollider = hit.collider; // verrou : pas de TP en boucle
                        TeleportInstant(hit.collider, hit.point);
                    }
                }
                // [MODIFIÉ] SlowTime : le monde ralentit (pas le joueur), uniquement tant qu'on regarde l'entité
                else if (hit.collider.CompareTag("SlowTime"))
                {
                    lookingAtSlowTime = true;
                }
                // [AJOUT] FastTime : le monde accélère (pas le joueur), uniquement tant qu'on regarde le bloc
                else if (hit.collider.CompareTag("FastTime"))
                {
                    lookingAtFastTime = true;
                }
                // [AJOUT] SlowTimePerk : le monde ralentit ; reste à 20 s tant qu'on regarde, puis 20 s après
                else if (hit.collider.CompareTag("SlowTimePerk"))
                {
                    // [MODIFIÉ] tant qu'on regarde, le timer reste bloqué à 20 s ; le décompte démarre quand on détourne le regard
                    StartTimePerk(slowPerkScale, "SlowTimePerk");
                }
                // [AJOUT] FastTimePerk : le monde accélère ; reste à 20 s tant qu'on regarde, puis 20 s après
                else if (hit.collider.CompareTag("FastTimePerk"))
                {
                    // [MODIFIÉ] idem : bloqué à 20 s tant qu'on regarde
                    StartTimePerk(fastPerkSpeed, "FastTimePerk");
                }
                // [AJOUT] SlowTimePerkConsume : le bloc disparaît, le monde ralentit 20 s
                else if (hit.collider.CompareTag("SlowTimePerkConsume"))
                {
                    ConsumePerkBlock(hit.collider);
                    StartTimePerk(slowPerkScale, "SlowTimePerkConsume");
                }
                // [AJOUT] FastTimePerkConsume : le bloc disparaît, le monde accélère 20 s
                else if (hit.collider.CompareTag("FastTimePerkConsume"))
                {
                    ConsumePerkBlock(hit.collider);
                    StartTimePerk(fastPerkSpeed, "FastTimePerkConsume");
                }
                // [MODIFIÉ] PerkAttract : donne le pouvoir d'attirer (bloqué à 20 s tant qu'on regarde le bloc)
                else if (hit.collider.CompareTag("PerkAttract"))
                {
                    StartGazePower(-1f, "PerkAttract");
                }
                // [MODIFIÉ] PerkRepel : donne le pouvoir de repousser (bloqué à 20 s tant qu'on regarde le bloc)
                else if (hit.collider.CompareTag("PerkRepel"))
                {
                    StartGazePower(1f, "PerkRepel");
                }
                // [AJOUT] Versions consommables : le bloc disparaît, pouvoir 20 s
                else if (hit.collider.CompareTag("PerkAttractConsume"))
                {
                    ConsumePerkBlock(hit.collider);
                    StartGazePower(-1f, "PerkAttractConsume");
                }
                else if (hit.collider.CompareTag("PerkRepelConsume"))
                {
                    ConsumePerkBlock(hit.collider);
                    StartGazePower(1f, "PerkRepelConsume");
                }
                // [AJOUT] Movable : déplacé par le regard seulement si un pouvoir est actif
                else if (hit.collider.CompareTag("Movable"))
                {
                    if (IsGazePowerActive())
                    {
                        EnsureMovablePhysics(hit.collider); // [AJOUT] toujours physique quand on le déplace
                        gazeMoveTarget = hit.collider;
                        gazeMoveSign = gazePowerSign;
                    }
                }
                else if (hit.collider.CompareTag("Backward"))
                {
                    targetSpeed = -maxBackwardSpeed;
                }
                else if (hit.collider.CompareTag("Forward"))
                {
                    targetSpeed = maxForwardSpeed;
                }
                else if (hit.collider.CompareTag("Crouch"))
                {
                    targetSpeed = maxForwardSpeed * 0.7f; // optionnel, garde un petit glide
                    Crouch(); // <-- instantané comme avant
                    ResetStandUpTimer();
                }
                else if (hit.collider.CompareTag("StableCrouch"))
                {
                    StableCrouch(); // <-- instantané comme avant
                    ResetStandUpTimer();
                }
                else if (hit.collider.CompareTag("StableJump"))
                {
                    if (!hasStableJumped)
                    {
                        StableJump(); // déclenche avec un mini buffer
                    }
                }
                else if (hit.collider.CompareTag("PastEcho"))
                {
                    if (positionHistory.Count > rewindFrames && !pastEchoLocked)
                    {
                        pastEchoLocked = true; // [AJOUT] verrou : regarder ailleurs pour relancer
                        StartCoroutine(RewindTimeSmooth());
                    }
                }
            }
        }
        else
        {
            teleportLockCollider = null; // [AJOUT] regard dans le vide : déverrouille la TP
            pastEchoLocked = false;      // [AJOUT] idem pour PastEcho

            if ((isCrouching || isStableCrouching) && standUpCoroutine == null)
            {
                standUpCoroutine = StartCoroutine(StandUpAfterDelay());
            }
        }
    }

    private void ApplyGravity()
    {
        if (characterController == null || isRewinding) return;

        // [AJOUT] Avec PlayerMovement : on lit son état au lieu d'appliquer une 2e gravité
        if (playerMovement != null)
        {
            isGrounded = playerMovement.IsGrounded;
            if (isGrounded && playerMovement.VerticalVelocity <= 0f) hasStableJumped = false;
            velocity.y = 0f;
            return;
        }

        isGrounded = characterController.isGrounded;
        if (isGrounded)
        {
            // Coller au sol et réinitialiser le saut stable
            if (velocity.y < 0f) velocity.y = -2f;
            hasStableJumped = false;
        }

        velocity.y += Physics.gravity.y * PlayerDeltaTime(); // [MODIFIÉ]
        // NOTE: on n'appelle plus Move ici; Move est fait dans Update avec l'horizontal
    }

    // [SUPPRIMÉ] TeleportToTargetSmooth() et TeleportTween() (tag Jump)

    // [AJOUT] --- Téléportation directe sur l'entité (tag Teleport) ---
    // Pose le joueur EN FACE de l'entité (côté joueur, au pied de la face regardée), dans la même frame.
    // Le controller n'est coupé que le temps de 3 lignes, donc aucun script ne peut appeler Move entre-temps.
    private void TeleportInstant(Collider target, Vector3 hitPoint)
    {
        if (player == null || characterController == null || target == null) return;

        nextTeleportTime = playerTime + teleportCooldown; // [MODIFIÉ] horloge joueur

        // Dimensions réelles de la capsule du joueur (en tenant compte de l'échelle)
        Vector3 scale = player.lossyScale;
        float height = characterController.height * scale.y;
        float radius = characterController.radius * Mathf.Max(scale.x, scale.z);
        Vector3 ccCenter = Vector3.Scale(characterController.center, scale);

        // Direction horizontale : du point regardé vers le joueur (on arrive de notre côté de l'entité)
        Vector3 toPlayer = player.position - hitPoint;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < 1e-4f) toPlayer = -PlanarForward();
        if (toPlayer.sqrMagnitude < 1e-4f) return;
        toPlayer.Normalize();

        // Point B : devant la face regardée, pieds au niveau de la base de l'entité
        Bounds b = target.bounds;
        Vector3 front = hitPoint + toPlayer * (radius + teleportFrontDistance);
        Vector3 destination = new Vector3(
            front.x - ccCenter.x,
            b.min.y + teleportLandingMargin - ccCenter.y + height * 0.5f,
            front.z - ccCenter.z);

        // Vérifie que la place est libre à l'arrivée (sinon on ne bouge pas : pas de joueur dans un mur)
        Vector3 capsuleCenter = destination + ccCenter;
        float half = Mathf.Max(height * 0.5f - radius, 0f);
        Collider[] overlaps = Physics.OverlapCapsule(
            capsuleCenter + Vector3.up * half,
            capsuleCenter - Vector3.up * half,
            radius,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        foreach (Collider col in overlaps)
        {
            if (col == target) continue;                       // l'entité elle-même
            if (col.transform.IsChildOf(player)) continue;     // le joueur lui-même
            Debug.LogWarning("Teleport annulé : pas assez de place devant " + target.name + " (bloqué par " + col.name + ")");
            return;
        }

        // A -> B direct
        characterController.enabled = false;
        player.position = destination;
        characterController.enabled = true;

        // Pas d'élan conservé après la TP
        velocity = Vector3.zero;
        currentSpeed = 0f;
        targetSpeed = 0f;
        if (playerMovement != null) playerMovement.ResetVerticalVelocity(); // [AJOUT]
    }

    // [MODIFIÉ] --- ImmunityPerk : reset de tous les perks en cours ---
    // Quand tu ajouteras de nouveaux perks (Speed, LowGravity...), c'est ici qu'on les annulera aussi.
    private void ResetAllPerks()
    {
        bool somethingWasActive = Time.unscaledTime < perkEndRealtime || IsGazePowerActive(); // [MODIFIÉ]

        // [AJOUT] pouvoir télékinétique : fin immédiate
        gazePowerEndRealtime = -1f;
        gazePowerSign = 0f;
        gazePowerName = "";

        // SlowTimePerk / FastTimePerk : fin immédiate, le temps revient à la normale
        perkEndRealtime = -1f;
        activePerkScale = 1f;
        activePerkName = "";
        if (somethingWasActive) perkResetFlashUntil = Time.unscaledTime + 2f; // [AJOUT] panneau de test

        if (somethingWasActive)
        {
            Debug.Log("ImmunityPerk : perks en cours annulés.");
        }
    }

    // [MODIFIÉ] Panneau de test : tag regardé + tous les effets actifs avec leurs timers
    private GUIStyle hudStyle;

    private void OnGUI()
    {
        if (!showTagHud) return;

        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.label);
            hudStyle.fontSize = 16;
            hudStyle.richText = true;
        }

        List<string> lines = new List<string>();

        // --- Regard ---
        if (isRewinding)
            lines.Add("<b>Regard :</b> bloqué (rembobinage)");
        else if (lookTagName == "")
            lines.Add("<b>Regard :</b> rien");
        else if (lookTooClose)
            lines.Add("<b>Regard :</b> " + lookTagName + " <color=#ff8080>(trop près, moins de " + minimumDistance + " m)</color>");
        else
            lines.Add("<b>Regard :</b> <color=#ffe066>" + lookTagName + "</color> (" + lookDistance.ToString("0.0") + " m)");

        // --- Déplacement ---
        if (Mathf.Abs(currentSpeed) > 0.05f)
            lines.Add("<color=#80ff80>Déplacement :</color> " + currentSpeed.ToString("0.0") + " m/s" + (currentSpeed < 0f ? " (recul)" : ""));

        // --- Accroupi ---
        if (isCrouching)
            lines.Add("<color=#80ff80>Crouch :</color> relevé dans " + Mathf.CeilToInt(standUpTimeLeft) + " s");
        if (isStableCrouching)
            lines.Add("<color=#80ff80>StableCrouch :</color> relevé dans " + Mathf.CeilToInt(standUpTimeLeft) + " s");

        // --- Saut ---
        if (hasStableJumped)
            lines.Add("<color=#80ff80>StableJump :</color> utilisé (retoucher le sol pour recharger)");

        // --- Téléportation ---
        float tpCooldownLeft = nextTeleportTime - playerTime;
        if (tpCooldownLeft > 0f)
            lines.Add("<color=#80ff80>Teleport :</color> recharge " + tpCooldownLeft.ToString("0.0") + " s");

        // --- PastEcho ---
        if (isRewinding)
        {
            lines.Add("<color=#80ff80>PastEcho :</color> rembobinage " + Mathf.RoundToInt(rewindProgress * 100f) + " %");
        }
        else if (positionHistory.Count > rewindFrames)
        {
            lines.Add("PastEcho : prêt");
        }
        else
        {
            int framesLeft = rewindFrames + 1 - positionHistory.Count;
            float secondsLeft = framesLeft * Mathf.Max(Time.unscaledDeltaTime, 0.001f);
            lines.Add("PastEcho : en charge (~" + Mathf.CeilToInt(secondsLeft) + " s)");
        }

        // --- Temps ---
        if (lookingAtFastTime)
            lines.Add("<color=#80c0ff>FastTime :</color> monde x" + Time.timeScale.ToString("0.##") + " (tant que tu regardes)");
        else if (lookingAtSlowTime)
            lines.Add("<color=#80c0ff>SlowTime :</color> monde x" + Time.timeScale.ToString("0.##") + " (tant que tu regardes)");

        if (Time.unscaledTime < perkEndRealtime && activePerkName != "")
        {
            bool holdingPerk = !isRewinding && !lookTooClose && lookTagName == activePerkName; // [MODIFIÉ]
            string state = (lookingAtFastTime || lookingAtSlowTime) ? " (en pause, regard prioritaire)"
                         : holdingPerk ? " (bloqué tant que tu regardes)" : "";
            lines.Add("<color=#80c0ff>" + activePerkName + " :</color> x" + activePerkScale.ToString("0.##") + ", "
                      + Mathf.CeilToInt(perkEndRealtime - Time.unscaledTime) + " s restantes" + state);
        }

        // [MODIFIÉ] Pouvoir télékinétique : nom, timer, et objet en train de bouger
        if (IsGazePowerActive())
        {
            bool holdingPower = !isRewinding && !lookTooClose && lookTagName == gazePowerName;
            string action = gazePowerSign < 0f ? "attirer" : "repousser";
            lines.Add("<color=#ffb060>" + gazePowerName + " :</color> pouvoir " + action + ", "
                      + Mathf.CeilToInt(gazePowerEndRealtime - Time.unscaledTime) + " s restantes"
                      + (holdingPower ? " (bloqué tant que tu regardes)" : ""));
        }
        if (gazeMoveTarget != null)
            lines.Add("<color=#ffb060>Movable :</color> " + (gazeMoveSign < 0f ? "attire " : "repousse ") + gazeMoveTarget.name);

        if (Time.unscaledTime < perkResetFlashUntil)
            lines.Add("<color=#ff80ff>ImmunityPerk :</color> perks annulés");

        lines.Add("Vitesse du monde : x" + Time.timeScale.ToString("0.##"));

        // --- Dessin ---
        float lineHeight = 22f;
        float width = 460f;
        float height = lines.Count * lineHeight + 12f;
        GUI.Box(new Rect(10f, 10f, width, height), GUIContent.none);
        for (int i = 0; i < lines.Count; i++)
        {
            GUI.Label(new Rect(18f, 16f + i * lineHeight, width - 16f, lineHeight), lines[i], hudStyle);
        }
    }

    // [AJOUT] --- Temps : SlowTime / FastTime ---
    // [MODIFIÉ] Les deux tags n'agissent que tant qu'on regarde l'entité. Sinon temps normal.
    private void UpdateTimeScale()
    {
        float scale = 1f;
        playerTimeProtected = false;

        if (lookingAtFastTime)
        {
            scale = fastTimeSpeed;        // [MODIFIÉ] le monde accélère...
            playerTimeProtected = true;   // ...mais le joueur garde sa vitesse
        }
        else if (lookingAtSlowTime)
        {
            scale = slowTimeScale;        // le monde ralentit...
            playerTimeProtected = true;         // ...mais le joueur garde sa vitesse
        }
        // [AJOUT] Sinon, un perk en cours (SlowTimePerk / FastTimePerk) s'applique jusqu'à la fin de ses 20 s
        else if (Time.unscaledTime < perkEndRealtime)
        {
            scale = activePerkScale;
            playerTimeProtected = true;   // le joueur garde sa vitesse
        }

        // [AJOUT] Animators du joueur en temps réel pendant SlowTime / FastTime, mode d'origine sinon
        if (playerTimeProtected != playerAnimatorsUnscaled)
        {
            SetPlayerAnimatorsUnscaled(playerTimeProtected);
        }

        if (!Mathf.Approximately(Time.timeScale, scale))
        {
            Time.timeScale = scale;
            // Physique fluide au ralenti (on ne touche pas au pas physique en accéléré)
            Time.fixedDeltaTime = baseFixedDeltaTime * Mathf.Min(scale, 1f);
        }
    }

    // [AJOUT] --- Perks consommables : le bloc disparaît ---
    // Le collider est coupé tout de suite (le regard ne peut pas le redéclencher),
    // puis le bloc rétrécit rapidement et se désactive.
    private void ConsumePerkBlock(Collider block)
    {
        if (block == null) return;
        block.enabled = false;
        StartCoroutine(VanishBlock(block.gameObject));
    }

    private IEnumerator VanishBlock(GameObject block)
    {
        Transform t = block.transform;
        Vector3 startScale = t.localScale;
        float duration = Mathf.Max(consumeVanishDuration, 0.01f);
        float time = 0f;

        while (time < duration && block != null)
        {
            time += PlayerDeltaTime();
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(time / duration));
            t.localScale = Vector3.Lerp(startScale, Vector3.zero, k);
            yield return null;
        }

        if (block != null)
        {
            block.SetActive(false);
            t.localScale = startScale; // taille d'origine conservée si on le réactive plus tard
        }
    }

    // [MODIFIÉ] Rend physiques tous les objets "Movable" au lancement (gravité + collisions)
    private void SetupMovables()
    {
        if (!movablePhysics) return;

        GameObject[] movables;
        try
        {
            movables = GameObject.FindGameObjectsWithTag("Movable");
        }
        catch (UnityException)
        {
            Debug.LogWarning("Movable : le tag \"Movable\" n'existe pas dans le Tag Manager.");
            return;
        }

        int ready = 0;
        foreach (GameObject go in movables)
        {
            Collider col = go.GetComponent<Collider>();
            if (col == null) col = go.GetComponentInChildren<Collider>();
            if (col == null)
            {
                Debug.LogWarning("Movable : " + go.name + " n'a pas de Collider, il ne peut pas être déplacé.");
                continue;
            }
            if (EnsureMovablePhysics(col) != null) ready++;
        }

        Debug.Log("Movable : " + ready + " objet(s) physique(s) sur " + movables.Length + " (gravité + collisions).");
    }

    // [AJOUT] Garantit qu'un objet Movable a un Rigidbody DYNAMIQUE (ni absent, ni kinematic, gravité active).
    // Appelé au lancement et à chaque fois qu'on regarde un Movable : impossible de l'oublier.
    private Rigidbody EnsureMovablePhysics(Collider col)
    {
        if (!movablePhysics || col == null) return col != null ? col.attachedRigidbody : null;

        Rigidbody rb = col.attachedRigidbody;
        if (rb == null)
        {
            // Un MeshCollider doit être "convex" pour tomber et rouler avec la physique
            MeshCollider meshCol = col as MeshCollider;
            if (meshCol != null) meshCol.convex = true;

            rb = col.gameObject.AddComponent<Rigidbody>();
            rb.mass = movableMass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (freezeMovableRotation) rb.constraints = RigidbodyConstraints.FreezeRotation;
        }

        // Un Rigidbody "Is Kinematic" ou sans gravité ne tombe pas et ne pousse pas les autres
        if (rb.isKinematic) rb.isKinematic = false;
        if (!rb.useGravity) rb.useGravity = true;
        return rb;
    }

    // [AJOUT] --- Pouvoir télékinétique ---
    private void StartGazePower(float sign, string powerName)
    {
        gazePowerSign = sign;
        gazePowerName = powerName;
        gazePowerEndRealtime = Time.unscaledTime + perkDuration; // 20 s, comme les autres perks
    }

    private bool IsGazePowerActive()
    {
        return Time.unscaledTime < gazePowerEndRealtime;
    }

    // [AJOUT] --- Regard télékinétique : déplacement de l'objet Movable regardé ---
    // Direction horizontale du mouvement de l'objet (vers le joueur ou à l'opposé)
    // Renvoie false si l'objet ne doit pas bouger (déjà assez près pour PerkAttract)
    private bool GetGazeMoveDirection(Vector3 objectPosition, out Vector3 direction)
    {
        direction = Vector3.zero;
        if (player == null) return false;

        Vector3 toPlayer = player.position - objectPosition;
        toPlayer.y = 0f;
        float planarDistance = toPlayer.magnitude;
        if (planarDistance < 1e-3f) return false;

        if (gazeMoveSign < 0f && planarDistance <= attractStopDistance) return false; // assez près : on s'arrête

        direction = (toPlayer / planarDistance) * (gazeMoveSign < 0f ? 1f : -1f);
        return true;
    }

    // Objets SANS Rigidbody : déplacés directement, en s'arrêtant devant les obstacles
    private void MoveGazeTargetWithoutPhysics()
    {
        if (gazeMoveTarget == null || gazeMoveTarget.attachedRigidbody != null) return;

        Transform t = gazeMoveTarget.transform;
        if (!GetGazeMoveDirection(t.position, out Vector3 dir)) return;

        float speed = gazeMoveSign < 0f ? attractSpeed : repelSpeed;
        float step = speed * Time.deltaTime; // temps du monde : SlowTime / FastTime l'affectent

        // Vérifie qu'aucun obstacle ne bloque le chemin (mur, autre objet, joueur)
        Bounds b = gazeMoveTarget.bounds;
        RaycastHit[] hits = Physics.BoxCastAll(b.center, b.extents * 0.9f, dir, Quaternion.identity, step + 0.02f,
                                              Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit h in hits)
        {
            if (h.collider == gazeMoveTarget || h.collider.transform.IsChildOf(t)) continue;
            // [MODIFIÉ] un objet déjà en contact (sol, mur) n'est plus considéré comme bloquant :
            // c'est ce qui empêchait de bouger un objet après qu'il ait touché une surface
            if (h.distance <= 0f) continue;
            return; // vraiment bloqué devant
        }

        t.position += dir * step;
    }

    // Objets AVEC Rigidbody : poussés par la physique (collisions réalistes)
    private void FixedUpdate()
    {
        if (gazeMoveTarget == null) return;
        Rigidbody rb = gazeMoveTarget.attachedRigidbody;
        if (rb == null) return;

        float speed = gazeMoveSign < 0f ? attractSpeed : repelSpeed;
        bool move = GetGazeMoveDirection(rb.position, out Vector3 dir);

        if (rb.isKinematic)
        {
            if (move) rb.MovePosition(rb.position + dir * speed * Time.fixedDeltaTime);
            return;
        }

        Vector3 current = rb.linearVelocity;
        current.y = 0f;
        Vector3 desired = move ? dir * speed : Vector3.zero; // assez près : on freine
        rb.AddForce((desired - current) * forceResponsiveness, ForceMode.Acceleration);
    }

    // [AJOUT] Lance un perk de temps : remplace le perk en cours s'il y en a un
    private void StartTimePerk(float scale, string perkName)
    {
        activePerkName = perkName; // [AJOUT] panneau de test
        activePerkScale = scale;
        perkEndRealtime = Time.unscaledTime + perkDuration;
    }

    // [AJOUT] Delta temps du joueur : temps réel pendant SlowTime / FastTime, sinon Time.deltaTime normal.
    // PUBLIC : dans PlayerMovement / script de souris, remplace Time.deltaTime par ObjectInteraction.PlayerDeltaTime()
    public static float PlayerDeltaTime()
    {
        if (playerTimeProtected) return Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        return Time.deltaTime;
    }

    // [AJOUT] Bascule les animators du joueur entre temps réel et leur mode d'origine
    private void SetPlayerAnimatorsUnscaled(bool unscaled)
    {
        for (int i = 0; i < playerAnimators.Length; i++)
        {
            if (playerAnimators[i] == null) continue;
            playerAnimators[i].updateMode = unscaled ? AnimatorUpdateMode.UnscaledTime : playerAnimatorModes[i];
        }
        playerAnimatorsUnscaled = unscaled;
    }

    // [AJOUT] Sécurité : si le script est désactivé ou détruit, le temps revient à la normale
    private void OnDisable()
    {
        Time.timeScale = 1f;
        if (baseFixedDeltaTime > 0f) Time.fixedDeltaTime = baseFixedDeltaTime;
        playerTimeProtected = false;
        if (playerAnimatorsUnscaled) SetPlayerAnimatorsUnscaled(false);
    }

    // --- Saut stable avec mini buffer (plus tolérant et moins "sec") ---
    private void StableJump()
    {
        lastStableJumpRequest = playerTime; // [MODIFIÉ] horloge joueur (identique en temps normal)
        StartCoroutine(TryDoStableJump());
    }

    private IEnumerator TryDoStableJump()
    {
        // attends 1 frame pour laisser isGrounded se mettre à jour proprement
        yield return null;
        // [MODIFIÉ] sol et saut passent par PlayerMovement s'il est présent
        bool grounded = playerMovement != null ? playerMovement.IsGrounded : characterController.isGrounded;
        if (grounded && playerTime - lastStableJumpRequest <= jumpBuffer)
        {
            if (playerMovement != null)
                playerMovement.Jump(stableJumpForce);
            else
                velocity.y = Mathf.Sqrt(2f * stableJumpForce * -Physics.gravity.y);
            hasStableJumped = true;
        }
    }

    private Vector3 PlanarForward()
    {
        if (camTransform == null) return Vector3.zero;
        Vector3 fwd = camTransform.forward;
        fwd.y = 0f;
        float mag = fwd.magnitude;
        if (mag < 1e-4f) return Vector3.zero;
        return fwd / mag;
    }

    // --- Crouch instantané (comme l’original) ---
    private void Crouch()
    {
        if (characterController == null) return;

        // [AJOUT] avec PlayerMovement : même accroupissement fluide que Ctrl
        if (playerMovement != null)
        {
            isCrouching = true;
            playerMovement.SetTagCrouch(true);
            return;
        }

        // Éviter la double division de la hauteur
        if (!isCrouching && characterController.height == originalHeight)
        {
            isCrouching = true;
            characterController.height = originalHeight / 2f;
        }
    }

    private void StableCrouch()
    {
        if (characterController == null) return;

        // [AJOUT] avec PlayerMovement : même accroupissement fluide que Ctrl
        if (playerMovement != null)
        {
            isStableCrouching = true;
            playerMovement.SetTagCrouch(true);
            return;
        }

        if (!isStableCrouching && characterController.height == originalHeight)
        {
            isStableCrouching = true;
            characterController.height = originalHeight / 2f;
        }
    }

    private void StandUp()
    {
        if (characterController == null) return;

        isCrouching = false;
        isStableCrouching = false;
        standUpCoroutine = null;

        // [AJOUT] avec PlayerMovement : il se relève dès qu'il y a la place au-dessus
        if (playerMovement != null)
        {
            playerMovement.SetTagCrouch(false);
            return;
        }

        characterController.height = originalHeight;
    }

    private void ResetStandUpTimer()
    {
        if (standUpCoroutine != null)
        {
            StopCoroutine(standUpCoroutine);
            standUpCoroutine = null;
        }
        standUpCoroutine = StartCoroutine(StandUpAfterDelay());
    }

    private IEnumerator StandUpAfterDelay()
    {
        // [MODIFIÉ] 5 s "temps joueur" : pas rallongé par SlowTime (identique en temps normal)
        float t = 0f;
        while (t < 5f)
        {
            standUpTimeLeft = 5f - t; // [AJOUT] panneau de test
            t += PlayerDeltaTime();
            yield return null;
        }
        StandUp();
    }

    // --- Historique positions/rotations pour rewind ---
    private void RecordHistory()
    {
        if (player == null) return;

        if (positionHistory.Count > 2000)
        {
            positionHistory.RemoveAt(0);
            rotationHistory.RemoveAt(0);
        }
        positionHistory.Add(player.position);
        rotationHistory.Add(player.rotation);
    }

    // --- Rewind fluide (interpolation entre points) ---
    private IEnumerator RewindTimeSmooth()
    {
        isRewinding = true;

        // [AJOUT] fige la caméra dans sa position actuelle
        if (camTransform != null) lockedCamLocalRotation = camTransform.localRotation;

        // [AJOUT] pause de PlayerMovement AVANT de couper le controller (plus de Move sur controller inactif)
        foreach (Behaviour paused in pausedDuringRewind)
        {
            if (paused != null) paused.enabled = false;
        }

        if (characterController != null)
            characterController.enabled = false;

        // [MODIFIÉ] Rewind rapide : durée fixe, plusieurs points d'historique parcourus par frame
        int last = positionHistory.Count - 1;
        int steps = Mathf.Min(rewindFrames, last);
        int targetIdx = last - steps;

        if (steps > 0)
        {
            float t = 0f;
            float duration = Mathf.Max(rewindDuration, 0.05f);
            while (t < duration)
            {
                t += PlayerDeltaTime(); // [MODIFIÉ] pas ralenti par SlowTime
                // Accélère puis freine : effet "bande rembobinée" dynamique
                rewindProgress = Mathf.Clamp01(t / duration); // [AJOUT] panneau de test
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
                float pos = last - k * steps;              // index flottant dans l'historique
                int i = Mathf.Clamp(Mathf.FloorToInt(pos), targetIdx, last);
                int j = Mathf.Min(i + 1, last);
                float f = pos - i;
                player.position = Vector3.Lerp(positionHistory[i], positionHistory[j], f);
                player.rotation = Quaternion.Slerp(rotationHistory[i], rotationHistory[j], f);
                yield return null;
            }

            // Arrivée exacte sur le point de départ du rewind
            player.position = positionHistory[targetIdx];
            player.rotation = rotationHistory[targetIdx];

            // On consomme d'un coup les points rembobinés
            positionHistory.RemoveRange(targetIdx + 1, steps);
            rotationHistory.RemoveRange(targetIdx + 1, steps);
        }

        if (characterController != null)
        {
            characterController.enabled = true;
            // Réinitialiser la vélocité après le rewind
            velocity = Vector3.zero;
            currentSpeed = 0f; // [AJOUT] pas d'élan horizontal après le rewind
            if (playerMovement != null) playerMovement.ResetVerticalVelocity(); // [AJOUT]
            characterController.Move(Vector3.zero);
        }

        // [AJOUT] reprise de PlayerMovement APRÈS avoir réactivé le controller
        foreach (Behaviour paused in pausedDuringRewind)
        {
            if (paused != null) paused.enabled = true;
        }

        isRewinding = false;
    }
}