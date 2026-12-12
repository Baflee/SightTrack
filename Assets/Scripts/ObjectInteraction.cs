using UnityEngine;
using System.Collections;
using System.Collections.Generic;

// ObjectInteraction : le regard du joueur (raycast depuis la caméra) déclenche l'effet du tag regardé.
// Familles de tags :
//   Déplacement : Forward, Backward, Crouch, StableCrouch, StableJump, Teleport
//   Temps       : SlowTime, FastTime, SlowTimePerk, FastTimePerk (+ versions Consume), PastEcho
//   Pouvoirs    : PerkAttract, PerkRepel (+ versions Consume) -> objets Movable, ImmunityPerk
//   Joueur      : PerkLowGravity, PerkDoubleJump, PerkSpeed, PerkGrapple, PerkAnchor (+ versions Consume)
// Nécessite PlayerMovement sur le joueur (gravité, saut, accroupissement).
public class ObjectInteraction : MonoBehaviour
{
    #region Réglages (Inspector)

    [Header("Références")]
    public Transform player;

    [Header("Regard")]
    public float raycastRange = 10f;
    public float minimumDistance = 2f;          // en dessous, le tag regardé n'a pas d'effet

    [Header("Déplacement (Forward / Backward / Crouch)")]
    [SerializeField] private float maxForwardSpeed = 6f;
    [SerializeField] private float maxBackwardSpeed = 15f;
    [SerializeField] private float accel = 14f;
    [SerializeField] private float decel = 18f;

    [Header("Saut (StableJump)")]
    [SerializeField] private float stableJumpForce = 10f;   // hauteur en mètres
    [SerializeField] private float jumpBuffer = 0.08f;

    [Header("Téléportation (Teleport)")]
    [SerializeField] private float teleportCooldown = 0.3f;
    [SerializeField] private float teleportLandingMargin = 0.05f;
    [SerializeField] private float teleportFrontDistance = 0.5f;

    [Header("Temps regardé (SlowTime / FastTime)")]
    [SerializeField] private float slowTimeScale = 0.3f;
    [SerializeField] private float fastTimeSpeed = 4f;

    [Header("Perks de temps (SlowTimePerk / FastTimePerk / Consume)")]
    [SerializeField] private float slowPerkScale = 0.3f;
    [SerializeField] private float fastPerkSpeed = 4f;
    [SerializeField] private float perkDuration = 20f;          // aussi utilisé par les pouvoirs Attract / Repel
    [SerializeField] private float consumeVanishDuration = 0.2f;

    [Header("Rembobinage (PastEcho)")]
    public int rewindFrames = 1000;
    [SerializeField] private float rewindDuration = 1.2f;
    [SerializeField] private Behaviour[] extraPauseDuringRewind; // scripts à mettre en pause en plus


    [Header("Pouvoir télékinétique (PerkAttract / PerkRepel -> Movable)")]
    [SerializeField] private float attractSpeed = 4f;
    [SerializeField] private float repelSpeed = 6f;
    [SerializeField] private float attractStopDistance = 2.5f;
    [SerializeField] private float forceResponsiveness = 10f;
    [SerializeField] private bool movablePhysics = true;        // Rigidbody automatique sur les Movable
    [SerializeField] private float movableMass = 5f;
    [SerializeField] private bool freezeMovableRotation = false;

    [Header("Grappin (PerkGrapple -> GrapplePoint)")]
    [SerializeField] private float grappleRange = 30f;       // portée du grappin (plus loin que le regard normal)
    [SerializeField] private float grappleMinDistance = 3f;  // trop près : pas de grappin

    [Header("Debug")]
    [SerializeField] private bool showTagHud = true;

    #endregion

    #region État

    private CharacterController characterController;
    private PlayerMovement playerMovement;
    private Transform camTransform;

    // Horloge du joueur : n'est jamais ralentie ni accélérée par les effets de temps
    private static bool playerTimeProtected;
    private float playerTime;

    // Déplacement
    private float currentSpeed;
    private float targetSpeed;

    // Accroupi / saut
    private bool isCrouching;
    private bool isStableCrouching;
    private Coroutine standUpCoroutine;
    private float standUpTimeLeft;
    private bool hasStableJumped;
    private float lastStableJumpRequest = -999f;

    // Téléportation
    private Collider teleportLockCollider;
    private float nextTeleportTime;

    // Temps
    private float baseFixedDeltaTime;
    private bool lookingAtSlowTime;
    private bool lookingAtFastTime;
    private float perkEndRealtime = -1f;
    private float activePerkScale = 1f;
    private string activePerkName = "";
    private Animator[] playerAnimators = new Animator[0];
    private AnimatorUpdateMode[] playerAnimatorModes = new AnimatorUpdateMode[0];
    private bool playerAnimatorsUnscaled;

    // Rembobinage
    private readonly List<Vector3> positionHistory = new List<Vector3>();
    private readonly List<Quaternion> rotationHistory = new List<Quaternion>();
    private readonly List<Behaviour> pausedDuringRewind = new List<Behaviour>();
    private bool isRewinding;
    private bool pastEchoLocked;
    private float rewindProgress;
    private Quaternion lockedCamLocalRotation;

    // Pouvoir télékinétique
    private float gazePowerEndRealtime = -1f;
    private float gazePowerSign;          // -1 = attirer, +1 = repousser
    private string gazePowerName = "";

    // Perks du joueur (cumulables entre eux)
    private float lowGravityEnd = -1f;
    private float doubleJumpEnd = -1f;
    private float speedEnd = -1f;
    private float grappleEnd = -1f;

    // Ancre : position où l'on revient à la fin du perk
    private bool anchorActive;
    private float anchorEnd = -1f;
    private Vector3 anchorPosition;
    private Collider grappleLockCollider;   // un grappin par regard
    private Collider gazeMoveTarget;      // objet Movable déplacé cette frame
    private float gazeMoveSign;

    // Panneau de debug
    private string lookTagName = "";
    private float lookDistance;
    private bool lookTooClose;
    private float perkResetFlashUntil = -1f;
    private GUIStyle hudStyle;
    private readonly List<string> hudLines = new List<string>();

    #endregion

    #region Cycle Unity

    private void Start()
    {
        if (player == null)
        {
            Debug.LogError("ObjectInteraction : assigne le joueur dans l'Inspector.");
            enabled = false;
            return;
        }

        characterController = player.GetComponent<CharacterController>();
        playerMovement = player.GetComponent<PlayerMovement>();
        if (characterController == null || playerMovement == null)
        {
            Debug.LogError("ObjectInteraction : le joueur doit avoir un CharacterController et PlayerMovement.");
            enabled = false;
            return;
        }

        if (Camera.main != null) camTransform = Camera.main.transform;
        else Debug.LogError("ObjectInteraction : aucune caméra avec le tag MainCamera.");

        baseFixedDeltaTime = Time.fixedDeltaTime;

        playerAnimators = player.root.GetComponentsInChildren<Animator>(true);
        playerAnimatorModes = new AnimatorUpdateMode[playerAnimators.Length];
        for (int i = 0; i < playerAnimators.Length; i++) playerAnimatorModes[i] = playerAnimators[i].updateMode;

        SetupRewindPause();
        SetupMovables();
    }

    private void Update()
    {
        playerTime += PlayerDeltaTime();

        if (!isRewinding)
        {
            RecordHistory();
            // StableJump se recharge en retouchant le sol
            if (playerMovement.IsGrounded && playerMovement.VerticalVelocity <= 0f) hasStableJumped = false;
        }

        lookingAtSlowTime = false;
        lookingAtFastTime = false;
        gazeMoveTarget = null;

        CheckAnchorReturn();
        TryGrapple();
        if (playerMovement.IsGrappling)
        {
            targetSpeed = 0f;     // pendant le grappin, les tags de déplacement ne s'appliquent pas
            currentSpeed = 0f;
        }
        else
        {
            CheckObject();
        }
        UpdateTimeScale();
        float now = Time.unscaledTime;
        playerMovement.SetPlayerPerks(now < lowGravityEnd, now < doubleJumpEnd, now < speedEnd);
        MoveGazeTargetWithoutPhysics();

        // Déplacement horizontal lissé (la gravité est gérée par PlayerMovement)
        float dt = PlayerDeltaTime();
        float rate = Mathf.Abs(targetSpeed) > Mathf.Abs(currentSpeed) ? accel : decel;
        currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, rate * dt);
        if (characterController.enabled)
        {
            characterController.Move(PlanarForward() * currentSpeed * dt);
        }

        // Le joueur reste droit : seul l'angle Y est conservé
        player.rotation = Quaternion.Euler(0f, player.rotation.eulerAngles.y, 0f);
    }

    // Objets Movable avec Rigidbody : poussés par la physique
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
        Vector3 desired = move ? dir * speed : Vector3.zero;
        rb.AddForce((desired - current) * forceResponsiveness, ForceMode.Acceleration);
    }

    // Pendant le rembobinage, la caméra reste figée
    private void LateUpdate()
    {
        if (isRewinding && camTransform != null) camTransform.localRotation = lockedCamLocalRotation;
    }

    // Sécurité : le temps revient à la normale si le script est désactivé
    private void OnDisable()
    {
        Time.timeScale = 1f;
        if (baseFixedDeltaTime > 0f) Time.fixedDeltaTime = baseFixedDeltaTime;
        playerTimeProtected = false;
        if (playerAnimatorsUnscaled) SetPlayerAnimatorsUnscaled(false);
    }

    #endregion

    #region Regard : lecture du tag

    private void CheckObject()
    {
        if (isRewinding || camTransform == null) return;

        targetSpeed = 0f;
        lookTagName = "";
        lookTooClose = false;

        if (!Physics.Raycast(camTransform.position, camTransform.forward, out RaycastHit hit, raycastRange))
        {
            // Regard dans le vide
            teleportLockCollider = null;
            pastEchoLocked = false;
            if ((isCrouching || isStableCrouching) && standUpCoroutine == null)
            {
                standUpCoroutine = StartCoroutine(StandUpAfterDelay());
            }
            return;
        }

        Collider col = hit.collider;
        string lookedTag = col.tag;

        // Verrous "une fois par regard" : on les libère dès qu'on regarde autre chose
        if (lookedTag != "Teleport") teleportLockCollider = null;
        if (lookedTag != "PastEcho") pastEchoLocked = false;

        lookTagName = lookedTag;
        lookDistance = Vector3.Distance(player.position, hit.point);
        lookTooClose = lookDistance < minimumDistance;
        if (lookTooClose) return;

        switch (lookedTag)
        {
            // --- Déplacement ---
            case "Forward":
                targetSpeed = maxForwardSpeed;
                break;

            case "Backward":
                targetSpeed = -maxBackwardSpeed;
                break;

            case "Crouch":
                targetSpeed = maxForwardSpeed * 0.7f;
                isCrouching = true;
                playerMovement.SetTagCrouch(true);
                ResetStandUpTimer();
                break;

            case "StableCrouch":
                isStableCrouching = true;
                playerMovement.SetTagCrouch(true);
                ResetStandUpTimer();
                break;

            case "StableJump":
                if (!hasStableJumped)
                {
                    lastStableJumpRequest = playerTime;
                    StartCoroutine(TryStableJump());
                }
                break;

            case "Teleport":
                if (col != teleportLockCollider && playerTime >= nextTeleportTime)
                {
                    teleportLockCollider = col;
                    TeleportInFrontOf(col, hit.point);
                }
                break;

            // --- Temps ---
            case "SlowTime": lookingAtSlowTime = true; break;
            case "FastTime": lookingAtFastTime = true; break;

            case "SlowTimePerk": StartTimePerk(slowPerkScale, lookedTag); break;
            case "FastTimePerk": StartTimePerk(fastPerkSpeed, lookedTag); break;
            case "SlowTimePerkConsume": ConsumeBlock(col); StartTimePerk(slowPerkScale, lookedTag); break;
            case "FastTimePerkConsume": ConsumeBlock(col); StartTimePerk(fastPerkSpeed, lookedTag); break;

            case "PastEcho":
                if (positionHistory.Count > rewindFrames && !pastEchoLocked)
                {
                    pastEchoLocked = true;
                    StartCoroutine(Rewind());
                }
                break;

            // --- Pouvoirs ---
            case "PerkAttract": StartGazePower(-1f, lookedTag); break;
            case "PerkRepel": StartGazePower(1f, lookedTag); break;
            case "PerkAttractConsume": ConsumeBlock(col); StartGazePower(-1f, lookedTag); break;
            case "PerkRepelConsume": ConsumeBlock(col); StartGazePower(1f, lookedTag); break;

            case "Movable":
                if (IsGazePowerActive())
                {
                    EnsureMovablePhysics(col);
                    gazeMoveTarget = col;
                    gazeMoveSign = gazePowerSign;
                }
                break;

            // --- Perks du joueur (bloqués à 20 s tant qu'on regarde le bloc) ---
            case "PerkLowGravity": lowGravityEnd = Time.unscaledTime + perkDuration; break;
            case "PerkDoubleJump": doubleJumpEnd = Time.unscaledTime + perkDuration; break;
            case "PerkSpeed": speedEnd = Time.unscaledTime + perkDuration; break;
            case "PerkLowGravityConsume": ConsumeBlock(col); lowGravityEnd = Time.unscaledTime + perkDuration; break;
            case "PerkDoubleJumpConsume": ConsumeBlock(col); doubleJumpEnd = Time.unscaledTime + perkDuration; break;
            case "PerkSpeedConsume": ConsumeBlock(col); speedEnd = Time.unscaledTime + perkDuration; break;
            case "PerkGrapple": grappleEnd = Time.unscaledTime + perkDuration; break;
            case "PerkGrappleConsume": ConsumeBlock(col); grappleEnd = Time.unscaledTime + perkDuration; break;
            case "PerkAnchor": StartAnchor(); break;
            case "PerkAnchorConsume": ConsumeBlock(col); StartAnchor(); break;

            case "ImmunityPerk":
                ResetAllPerks();
                break;
        }
    }

    // Grappin : pendant PerkGrapple, regarder un GrapplePoint (jusqu'à 30 m) tire le joueur vers lui
    private void TryGrapple()
    {
        if (isRewinding || camTransform == null || playerMovement.IsGrappling) return;
        if (Time.unscaledTime >= grappleEnd) { grappleLockCollider = null; return; }

        if (!Physics.Raycast(camTransform.position, camTransform.forward, out RaycastHit hit, grappleRange)
            || hit.collider.tag != "GrapplePoint")
        {
            grappleLockCollider = null; // on regarde ailleurs : un nouveau grappin sera possible
            return;
        }

        if (hit.collider == grappleLockCollider) return;
        if (Vector3.Distance(camTransform.position, hit.point) < grappleMinDistance) return;

        grappleLockCollider = hit.collider;
        currentSpeed = 0f;
        playerMovement.StartGrapple(hit.point + hit.normal * 0.6f); // un peu devant la surface
    }

    private Vector3 PlanarForward()
    {
        if (camTransform == null) return Vector3.zero;
        Vector3 fwd = camTransform.forward;
        fwd.y = 0f;
        float mag = fwd.magnitude;
        return mag < 1e-4f ? Vector3.zero : fwd / mag;
    }

    #endregion

    #region Déplacement : accroupi, saut, téléportation

    private void ResetStandUpTimer()
    {
        if (standUpCoroutine != null) StopCoroutine(standUpCoroutine);
        standUpCoroutine = StartCoroutine(StandUpAfterDelay());
    }

    // Se relève 5 s (temps du joueur) après avoir quitté le tag des yeux
    private IEnumerator StandUpAfterDelay()
    {
        float t = 0f;
        while (t < 5f)
        {
            standUpTimeLeft = 5f - t;
            t += PlayerDeltaTime();
            yield return null;
        }

        isCrouching = false;
        isStableCrouching = false;
        standUpCoroutine = null;
        playerMovement.SetTagCrouch(false);
    }

    // Attend une frame que le sol soit à jour, puis saute si on est toujours dans la fenêtre de tolérance
    private IEnumerator TryStableJump()
    {
        yield return null;
        if (playerMovement.IsGrounded && playerTime - lastStableJumpRequest <= jumpBuffer)
        {
            playerMovement.Jump(stableJumpForce);
            hasStableJumped = true;
        }
    }

    // Téléporte le joueur devant la face regardée, au niveau de la base de l'entité, dans la même frame
    private void TeleportInFrontOf(Collider target, Vector3 hitPoint)
    {
        nextTeleportTime = playerTime + teleportCooldown;

        Vector3 scale = player.lossyScale;
        float height = characterController.height * scale.y;
        float radius = characterController.radius * Mathf.Max(scale.x, scale.z);
        Vector3 ccCenter = Vector3.Scale(characterController.center, scale);

        // On arrive de notre côté de l'entité
        Vector3 toPlayer = player.position - hitPoint;
        toPlayer.y = 0f;
        if (toPlayer.sqrMagnitude < 1e-4f) toPlayer = -PlanarForward();
        if (toPlayer.sqrMagnitude < 1e-4f) return;
        toPlayer.Normalize();

        Vector3 front = hitPoint + toPlayer * (radius + teleportFrontDistance);
        Vector3 destination = new Vector3(
            front.x - ccCenter.x,
            target.bounds.min.y + teleportLandingMargin - ccCenter.y + height * 0.5f,
            front.z - ccCenter.z);

        // Place libre à l'arrivée ? Sinon on ne bouge pas (pas de joueur dans un mur)
        Vector3 capsuleCenter = destination + ccCenter;
        float half = Mathf.Max(height * 0.5f - radius, 0f);
        Collider[] overlaps = Physics.OverlapCapsule(capsuleCenter + Vector3.up * half, capsuleCenter - Vector3.up * half,
                                                     radius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (Collider c in overlaps)
        {
            if (c == target || c.transform.IsChildOf(player)) continue;
            Debug.LogWarning("Teleport annulé : pas assez de place devant " + target.name + " (bloqué par " + c.name + ")");
            return;
        }

        characterController.enabled = false;
        player.position = destination;
        characterController.enabled = true;

        currentSpeed = 0f;
        targetSpeed = 0f;
        playerMovement.ResetVerticalVelocity();
    }

    #endregion

    #region Temps : SlowTime / FastTime / perks

    // Temps du joueur : temps réel pendant un effet de temps, sinon Time.deltaTime.
    // Utilisé par PlayerMovement, HeadBob, FPSHands, FPSLegs, DynamicFOV.
    public static float PlayerDeltaTime()
    {
        return playerTimeProtected ? Mathf.Min(Time.unscaledDeltaTime, 0.1f) : Time.deltaTime;
    }

    // Priorité : FastTime regardé > SlowTime regardé > perk en cours > temps normal
    private void UpdateTimeScale()
    {
        float scale = 1f;
        if (lookingAtFastTime) scale = fastTimeSpeed;
        else if (lookingAtSlowTime) scale = slowTimeScale;
        else if (Time.unscaledTime < perkEndRealtime) scale = activePerkScale;

        playerTimeProtected = lookingAtFastTime || lookingAtSlowTime || Time.unscaledTime < perkEndRealtime;
        if (playerTimeProtected != playerAnimatorsUnscaled) SetPlayerAnimatorsUnscaled(playerTimeProtected);

        if (!Mathf.Approximately(Time.timeScale, scale))
        {
            Time.timeScale = scale;
            Time.fixedDeltaTime = baseFixedDeltaTime * Mathf.Min(scale, 1f); // physique fluide au ralenti
        }
    }

    // Remplace le perk en cours ; appelé à chaque frame où l'on regarde le bloc, le timer reste donc plein
    private void StartTimePerk(float scale, string perkName)
    {
        activePerkName = perkName;
        activePerkScale = scale;
        perkEndRealtime = Time.unscaledTime + perkDuration;
    }

    private void SetPlayerAnimatorsUnscaled(bool unscaled)
    {
        for (int i = 0; i < playerAnimators.Length; i++)
        {
            if (playerAnimators[i] != null)
                playerAnimators[i].updateMode = unscaled ? AnimatorUpdateMode.UnscaledTime : playerAnimatorModes[i];
        }
        playerAnimatorsUnscaled = unscaled;
    }

    // Versions Consume : le collider est coupé tout de suite, puis le bloc rétrécit et disparaît
    private void ConsumeBlock(Collider block)
    {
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
            t.localScale = Vector3.Lerp(startScale, Vector3.zero, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(time / duration)));
            yield return null;
        }

        if (block != null)
        {
            block.SetActive(false);
            t.localScale = startScale;
        }
    }

    // ImmunityPerk : annule tous les perks et pouvoirs en cours
    private void ResetAllPerks()
    {
        float now = Time.unscaledTime;
        bool somethingWasActive = now < perkEndRealtime || IsGazePowerActive()
                                  || now < lowGravityEnd || now < doubleJumpEnd || now < speedEnd || now < grappleEnd
                                  || anchorActive;

        anchorActive = false;   // l'ancre est annulée : pas de retour
        anchorEnd = -1f;
        grappleEnd = -1f;
        lowGravityEnd = -1f;
        doubleJumpEnd = -1f;
        speedEnd = -1f;

        perkEndRealtime = -1f;
        activePerkScale = 1f;
        activePerkName = "";
        gazePowerEndRealtime = -1f;
        gazePowerSign = 0f;
        gazePowerName = "";

        if (somethingWasActive)
        {
            perkResetFlashUntil = Time.unscaledTime + 2f;
            Debug.Log("ImmunityPerk : perks en cours annulés.");
        }
    }

    #endregion

    #region Rembobinage (PastEcho)

    // Scripts mis en pause pendant le rembobinage : PlayerMovement, souris, + ceux de l'Inspector
    private void SetupRewindPause()
    {
        pausedDuringRewind.Add(playerMovement);

        if (extraPauseDuringRewind != null)
        {
            foreach (Behaviour extra in extraPauseDuringRewind)
                if (extra != null && extra != this && !pausedDuringRewind.Contains(extra)) pausedDuringRewind.Add(extra);
        }

        List<MonoBehaviour> candidates = new List<MonoBehaviour>(player.root.GetComponentsInChildren<MonoBehaviour>(true));
        if (camTransform != null) candidates.AddRange(camTransform.GetComponentsInChildren<MonoBehaviour>(true));

        foreach (MonoBehaviour mb in candidates)
        {
            if (mb == null || mb == this || pausedDuringRewind.Contains(mb)) continue;
            string typeName = mb.GetType().Name.ToLower();
            if (typeName.Contains("look") || typeName.Contains("mouse") || typeName == "cameracontroller")
                pausedDuringRewind.Add(mb);
        }

        foreach (Behaviour b in pausedDuringRewind)
            Debug.Log("PastEcho mettra en pause : " + b.GetType().Name + " (" + b.gameObject.name + ")");
    }

    private void RecordHistory()
    {
        if (positionHistory.Count > 2000)
        {
            positionHistory.RemoveAt(0);
            rotationHistory.RemoveAt(0);
        }
        positionHistory.Add(player.position);
        rotationHistory.Add(player.rotation);
    }

    // Rejoue l'historique à l'envers en une durée fixe (accélère puis freine)
    // Rejoue l'historique à l'envers en une durée fixe (accélère puis freine)
    private IEnumerator Rewind()
    {
        isRewinding = true;
        if (camTransform != null) lockedCamLocalRotation = camTransform.localRotation;

        foreach (Behaviour b in pausedDuringRewind) if (b != null) b.enabled = false;
        characterController.enabled = false;

        int last = positionHistory.Count - 1;
        int steps = Mathf.Min(rewindFrames, last);
        int targetIdx = last - steps;

        if (steps > 0)
        {
            float duration = Mathf.Max(rewindDuration, 0.05f);
            for (float t = 0f; t < duration; )
            {
                t += PlayerDeltaTime();
                rewindProgress = Mathf.Clamp01(t / duration);
                float pos = last - Mathf.SmoothStep(0f, 1f, rewindProgress) * steps;
                int i = Mathf.Clamp(Mathf.FloorToInt(pos), targetIdx, last);
                int j = Mathf.Min(i + 1, last);
                float f = pos - i;
                player.position = Vector3.Lerp(positionHistory[i], positionHistory[j], f);
                player.rotation = Quaternion.Slerp(rotationHistory[i], rotationHistory[j], f);
                yield return null;
            }

            player.position = positionHistory[targetIdx];
            player.rotation = rotationHistory[targetIdx];
            positionHistory.RemoveRange(targetIdx + 1, steps);
            rotationHistory.RemoveRange(targetIdx + 1, steps);
        }

        characterController.enabled = true;
        currentSpeed = 0f;
        playerMovement.ResetVerticalVelocity();
        characterController.Move(Vector3.zero);

        // Reprise APRÈS avoir réactivé le controller (pas de Move sur controller inactif)
        foreach (Behaviour b in pausedDuringRewind) if (b != null) b.enabled = true;
        isRewinding = false;
    }

    // --- PerkAnchor ---
    // L'ancre est posée là où tu te trouves en regardant le bloc.
    // Le re-regarder pendant que l'ancre est active ne la déplace pas : ça garde juste le timer à 20 s.
    private void StartAnchor()
    {
        if (!anchorActive)
        {
            anchorActive = true;
            anchorPosition = player.position;
        }
        anchorEnd = Time.unscaledTime + perkDuration;
    }

    // À la fin des 20 s : téléportation instantanée sur l'ancre, quel que soit le FPS.
    // Jamais pendant un PastEcho : le retour attend la fin du rembobinage en cours.
    private void CheckAnchorReturn()
    {
        if (!anchorActive || isRewinding || Time.unscaledTime < anchorEnd) return;

        anchorActive = false;
        playerMovement.ResetVerticalVelocity();   // lâche le grappin, annule l'élan et la chute

        characterController.enabled = false;
        player.position = anchorPosition;
        characterController.enabled = true;

        currentSpeed = 0f;
        targetSpeed = 0f;
        teleportLockCollider = null;
    }

    #endregion

    #region Pouvoir télékinétique (Movable)

    private void StartGazePower(float sign, string powerName)
    {
        gazePowerSign = sign;
        gazePowerName = powerName;
        gazePowerEndRealtime = Time.unscaledTime + perkDuration;
    }

    private bool IsGazePowerActive()
    {
        return Time.unscaledTime < gazePowerEndRealtime;
    }

    // Rend physiques (gravité + collisions) tous les objets Movable au lancement
    private void SetupMovables()
    {
        if (!movablePhysics) return;

        GameObject[] movables;
        try { movables = GameObject.FindGameObjectsWithTag("Movable"); }
        catch (UnityException) { return; } // le tag n'existe pas encore

        int ready = 0;
        foreach (GameObject go in movables)
        {
            Collider col = go.GetComponent<Collider>();
            if (col == null) col = go.GetComponentInChildren<Collider>();
            if (col == null)
            {
                Debug.LogWarning("Movable : " + go.name + " n'a pas de Collider.");
                continue;
            }
            if (EnsureMovablePhysics(col) != null) ready++;
        }
        Debug.Log("Movable : " + ready + " objet(s) physique(s) sur " + movables.Length + ".");
    }

    // Garantit un Rigidbody dynamique (ajouté s'il manque, ni kinematic, gravité active)
    private Rigidbody EnsureMovablePhysics(Collider col)
    {
        Rigidbody rb = col.attachedRigidbody;
        if (!movablePhysics) return rb;

        if (rb == null)
        {
            MeshCollider meshCol = col as MeshCollider;
            if (meshCol != null) meshCol.convex = true; // obligatoire pour la physique

            rb = col.gameObject.AddComponent<Rigidbody>();
            rb.mass = movableMass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (freezeMovableRotation) rb.constraints = RigidbodyConstraints.FreezeRotation;
        }

        rb.isKinematic = false;
        rb.useGravity = true;
        return rb;
    }

    // Direction horizontale de l'objet (vers le joueur ou à l'opposé) ; false = ne bouge pas
    private bool GetGazeMoveDirection(Vector3 objectPosition, out Vector3 direction)
    {
        direction = Vector3.zero;
        Vector3 toPlayer = player.position - objectPosition;
        toPlayer.y = 0f;
        float distance = toPlayer.magnitude;
        if (distance < 1e-3f) return false;
        if (gazeMoveSign < 0f && distance <= attractStopDistance) return false; // assez près

        direction = toPlayer / distance * (gazeMoveSign < 0f ? 1f : -1f);
        return true;
    }

    // Objets sans Rigidbody (seulement si movablePhysics est décoché) : déplacés directement
    private void MoveGazeTargetWithoutPhysics()
    {
        if (gazeMoveTarget == null || gazeMoveTarget.attachedRigidbody != null) return;

        Transform t = gazeMoveTarget.transform;
        if (!GetGazeMoveDirection(t.position, out Vector3 dir)) return;

        float step = (gazeMoveSign < 0f ? attractSpeed : repelSpeed) * Time.deltaTime; // temps du monde

        Bounds b = gazeMoveTarget.bounds;
        RaycastHit[] hits = Physics.BoxCastAll(b.center, b.extents * 0.9f, dir, Quaternion.identity, step + 0.02f,
                                              Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit h in hits)
        {
            if (h.collider == gazeMoveTarget || h.collider.transform.IsChildOf(t)) continue;
            if (h.distance <= 0f) continue; // simple contact (sol, mur) : pas bloquant
            return;                         // obstacle devant
        }
        t.position += dir * step;
    }

    #endregion

    #region Panneau de debug

    private void OnGUI()
    {
        if (!showTagHud) return;

        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.label);
            hudStyle.fontSize = 16;
            hudStyle.richText = true;
        }

        hudLines.Clear();

        // Regard
        if (isRewinding) hudLines.Add("<b>Regard :</b> bloqué (rembobinage)");
        else if (lookTagName == "") hudLines.Add("<b>Regard :</b> rien");
        else if (lookTooClose) hudLines.Add("<b>Regard :</b> " + lookTagName + " <color=#ff8080>(trop près, moins de " + minimumDistance + " m)</color>");
        else hudLines.Add("<b>Regard :</b> <color=#ffe066>" + lookTagName + "</color> (" + lookDistance.ToString("0.0") + " m)");

        // Déplacement
        if (Mathf.Abs(currentSpeed) > 0.05f)
            hudLines.Add("<color=#80ff80>Déplacement :</color> " + currentSpeed.ToString("0.0") + " m/s" + (currentSpeed < 0f ? " (recul)" : ""));
        if (isCrouching)
            hudLines.Add("<color=#80ff80>Crouch :</color> relevé dans " + Mathf.CeilToInt(standUpTimeLeft) + " s");
        if (isStableCrouching)
            hudLines.Add("<color=#80ff80>StableCrouch :</color> relevé dans " + Mathf.CeilToInt(standUpTimeLeft) + " s");
        if (hasStableJumped)
            hudLines.Add("<color=#80ff80>StableJump :</color> utilisé (retoucher le sol pour recharger)");
        float tpCooldownLeft = nextTeleportTime - playerTime;
        if (tpCooldownLeft > 0f)
            hudLines.Add("<color=#80ff80>Teleport :</color> recharge " + tpCooldownLeft.ToString("0.0") + " s");

        // PastEcho
        if (isRewinding)
            hudLines.Add("<color=#80ff80>PastEcho :</color> rembobinage " + Mathf.RoundToInt(rewindProgress * 100f) + " %");
        else if (positionHistory.Count > rewindFrames)
            hudLines.Add("PastEcho : prêt");
        else
            hudLines.Add("PastEcho : en charge (~" + Mathf.CeilToInt((rewindFrames + 1 - positionHistory.Count) * Mathf.Max(Time.unscaledDeltaTime, 0.001f)) + " s)");

        // Temps
        if (lookingAtFastTime)
            hudLines.Add("<color=#80c0ff>FastTime :</color> monde x" + Time.timeScale.ToString("0.##") + " (tant que tu regardes)");
        else if (lookingAtSlowTime)
            hudLines.Add("<color=#80c0ff>SlowTime :</color> monde x" + Time.timeScale.ToString("0.##") + " (tant que tu regardes)");

        if (Time.unscaledTime < perkEndRealtime && activePerkName != "")
        {
            bool holding = !isRewinding && !lookTooClose && lookTagName == activePerkName;
            string state = (lookingAtFastTime || lookingAtSlowTime) ? " (en pause, regard prioritaire)"
                         : holding ? " (bloqué tant que tu regardes)" : "";
            hudLines.Add("<color=#80c0ff>" + activePerkName + " :</color> x" + activePerkScale.ToString("0.##") + ", "
                         + Mathf.CeilToInt(perkEndRealtime - Time.unscaledTime) + " s restantes" + state);
        }

        // Pouvoirs
        if (IsGazePowerActive())
        {
            bool holding = !isRewinding && !lookTooClose && lookTagName == gazePowerName;
            hudLines.Add("<color=#ffb060>" + gazePowerName + " :</color> pouvoir " + (gazePowerSign < 0f ? "attirer" : "repousser") + ", "
                         + Mathf.CeilToInt(gazePowerEndRealtime - Time.unscaledTime) + " s restantes"
                         + (holding ? " (bloqué tant que tu regardes)" : ""));
        }
        if (gazeMoveTarget != null)
            hudLines.Add("<color=#ffb060>Movable :</color> " + (gazeMoveSign < 0f ? "attire " : "repousse ") + gazeMoveTarget.name);
        // Perks du joueur
        AddPlayerPerkLine("PerkLowGravity", lowGravityEnd, "sauts lunaires");
        AddPlayerPerkLine("PerkDoubleJump", doubleJumpEnd, "double saut");
        AddPlayerPerkLine("PerkSpeed", speedEnd, "vitesse x1.5, endurance");
        AddPlayerPerkLine("PerkGrapple", grappleEnd, "regarde un GrapplePoint");
        if (anchorActive) AddPlayerPerkLine("PerkAnchor", anchorEnd, "retour à l'ancre à la fin");
        if (playerMovement.IsGrappling)
            hudLines.Add("<color=#c080ff>Grappin :</color> traction en cours (Espace pour lâcher)");

        if (Time.unscaledTime < perkResetFlashUntil)
            hudLines.Add("<color=#ff80ff>ImmunityPerk :</color> perks annulés");

        hudLines.Add("Vitesse du monde : x" + Time.timeScale.ToString("0.##"));

        // Dessin
        const float lineHeight = 22f;
        const float width = 460f;
        GUI.Box(new Rect(10f, 10f, width, hudLines.Count * lineHeight + 12f), GUIContent.none);
        for (int i = 0; i < hudLines.Count; i++)
            GUI.Label(new Rect(18f, 16f + i * lineHeight, width - 16f, lineHeight), hudLines[i], hudStyle);
    }

    private void AddPlayerPerkLine(string perkName, float endTime, string effect)
    {
        if (Time.unscaledTime >= endTime) return;
        bool holding = !isRewinding && !lookTooClose && lookTagName.StartsWith(perkName);
        hudLines.Add("<color=#c080ff>" + perkName + " :</color> " + effect + ", "
                     + Mathf.CeilToInt(endTime - Time.unscaledTime) + " s restantes"
                     + (holding ? " (bloqué tant que tu regardes)" : ""));
    }

    #endregion
}