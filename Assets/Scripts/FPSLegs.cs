using UnityEngine;
using UnityEngine.Rendering;

// FPSLegs : jambes et pieds low poly provisoires, visibles en regardant vers le bas.
// À placer sur le PLAYER (l'objet qui a le CharacterController et PlayerMovement).
// Les jambes sont animées par le code (IK simple à 2 os) au rythme des pas :
// les pieds se posent au sol, se lèvent en avançant, plient les genoux accroupi, se replient en l'air.
// Elles projettent une ombre, ne bloquent pas le regard (Ignore Raycast) et n'ont aucun collider.
public class FPSLegs : MonoBehaviour
{
    [Header("Apparence (provisoire)")]
    [SerializeField] private Material legMaterial;     // vide = couleur ci-dessous
    [SerializeField] private Material shoeMaterial;
    [SerializeField] private Color legColor = new Color(0.18f, 0.22f, 0.32f);   // pantalon
    [SerializeField] private Color shoeColor = new Color(0.08f, 0.08f, 0.09f);  // chaussures

    [Header("Proportions (mètres)")]
    [SerializeField] private float thighLength = 0.46f;
    [SerializeField] private float shinLength = 0.44f;
    [SerializeField] private float legThickness = 0.13f;
    [SerializeField] private float hipWidth = 0.12f;          // écart de chaque jambe par rapport au centre
    [SerializeField] private float bodyBackOffset = 0.12f;    // corps un peu en arrière de la caméra : on voit ses pieds devant

    [Header("Marche")]
    [SerializeField] private float walkStepsPerSecond = 1.9f; // mêmes valeurs que HeadBob : pas synchronisés
    [SerializeField] private float runStepsPerSecond = 2.6f;
    [SerializeField] private float footLift = 0.12f;          // hauteur du pied levé
    [SerializeField] private float maxStepLength = 0.65f;

    [Header("Atterrissage")]
    [SerializeField] private float landingSquash = 0.28f;      // [AJOUT] les hanches descendent, genoux pliés (mètres)
    [SerializeField] private float landingSquashTime = 0.4f;   // [AJOUT] durée de la récupération

    [Header("Accroupi / en l'air")]
    [SerializeField] private float crouchHipDrop = 0.38f;     // les hanches descendent, les genoux plient
    [SerializeField] private float airTuck = 0.22f;           // pieds repliés en l'air

    private CharacterController cc;
    private PlayerMovement pm;

    private Transform legsRoot;
    private Leg left, right;

    private Vector3 lastPosition;
    private float phase;
    private float moveWeight;
    private float runWeight;
    private float crouchWeight;
    private float airWeight;
    private int lastLandingCount;   // [AJOUT]
    private float squash;           // [AJOUT] 0 -> 1 juste après un atterrissage
    private float facingYaw;
    private float direction = 1f;

    private class Leg
    {
        public Transform hip, knee, ankle;
        public float side;
    }

    private void Start()
    {
        cc = GetComponent<CharacterController>();
        pm = GetComponent<PlayerMovement>();
        if (cc == null)
        {
            Debug.LogWarning("FPSLegs : à placer sur le Player (avec son CharacterController).");
            enabled = false;
            return;
        }

        if (legMaterial == null) legMaterial = CreateMaterial("Pantalon (provisoire)", legColor);
        if (shoeMaterial == null) shoeMaterial = CreateMaterial("Chaussures (provisoire)", shoeColor);

        legsRoot = new GameObject("Jambes (FPSLegs)").transform;
        legsRoot.SetParent(transform, false);

        // Bassin
        AddPart(legsRoot, PrimitiveType.Cube, "Bassin", Vector3.zero, Vector3.zero,
                new Vector3(hipWidth * 2f + legThickness, 0.16f, 0.2f), legMaterial);

        left = BuildLeg(-1f);
        right = BuildLeg(1f);

        foreach (Transform t in legsRoot.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = 2; // "Ignore Raycast" : le regard passe à travers
        }

        lastPosition = transform.position;
    }

    private void LateUpdate()
    {
        float dt = ObjectInteraction.PlayerDeltaTime(); // pas affecté par SlowTime / FastTime
        if (dt <= 0f || legsRoot == null) return;

        // --- Vitesse réelle, dans le repère du joueur ---
        Vector3 delta = transform.position - lastPosition;
        lastPosition = transform.position;
        delta.y = 0f;
        Vector3 worldVel = delta / dt;
        if (worldVel.magnitude > 30f || !cc.enabled) worldVel = Vector3.zero; // téléportation / rembobinage
        Vector3 localVel = transform.InverseTransformDirection(worldVel);
        float speed = new Vector3(localVel.x, 0f, localVel.z).magnitude;

        bool grounded = pm == null || pm.IsGrounded;
        bool crouching = pm != null && pm.IsCrouching;
        bool running = pm != null && pm.IsSprinting;

        moveWeight = Mathf.MoveTowards(moveWeight, (grounded && speed > 0.3f) ? 1f : 0f, 5f * dt);
        runWeight = Mathf.MoveTowards(runWeight, running ? 1f : 0f, 3f * dt);
        crouchWeight = Mathf.MoveTowards(crouchWeight, crouching ? 1f : 0f, 5f * dt);
        airWeight = Mathf.MoveTowards(airWeight, grounded ? 0f : 1f, 6f * dt);

        // [AJOUT] atterrissage : genoux pliés selon la force du choc, puis on se redresse
        if (pm != null && pm.LandingCount != lastLandingCount)
        {
            lastLandingCount = pm.LandingCount;
            squash = Mathf.Max(squash, pm.LandingImpact);
            airWeight = 0f; // pieds posés tout de suite
        }
        squash = Mathf.MoveTowards(squash, 0f, dt / Mathf.Max(landingSquashTime, 0.05f));

        // --- Orientation des jambes : vers la direction du mouvement (marche arrière = jambes de face) ---
        if (speed > 0.3f)
        {
            direction = localVel.z < -0.1f ? -1f : 1f;
            Vector3 v = localVel * direction;
            float targetYaw = Mathf.Clamp(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, -80f, 80f);
            facingYaw = Mathf.LerpAngle(facingYaw, targetYaw, 1f - Mathf.Exp(-8f * dt));
        }
        else
        {
            facingYaw = Mathf.LerpAngle(facingYaw, 0f, 1f - Mathf.Exp(-4f * dt));
        }

        // --- Rythme des pas ---
        float cadence = Mathf.Lerp(walkStepsPerSecond, runStepsPerSecond, runWeight);
        if (moveWeight > 0f) phase += dt * cadence * Mathf.PI * direction;
        float stepLength = Mathf.Min(speed / Mathf.Max(cadence, 0.1f), maxStepLength) * moveWeight;

        // --- Position du bassin : sol (bas de la capsule) + longueur de jambe ---
        float groundY = cc.center.y - cc.height * 0.5f;
        float legLength = thighLength + shinLength + 0.06f;
        float hipY = groundY + legLength - 0.04f - crouchHipDrop * crouchWeight
                     - landingSquash * Mathf.SmoothStep(0f, 1f, squash); // [AJOUT]
        legsRoot.localPosition = new Vector3(0f, hipY, -bodyBackOffset);
        legsRoot.localRotation = Quaternion.Euler(0f, facingYaw, 0f);

        float hipHeight = hipY - groundY;

        SolveLeg(left, phase, stepLength, hipHeight);
        SolveLeg(right, phase + Mathf.PI, stepLength, hipHeight);
    }

    // IK à 2 os dans le plan avant/arrière : place la cheville sur sa cible et plie le genou vers l'avant
    private void SolveLeg(Leg leg, float legPhase, float stepLength, float hipHeight)
    {
        float s = Mathf.Sin(legPhase);
        float c = Mathf.Cos(legPhase);

        // Le pied levé (cos > 0) va dans le sens du déplacement ; le pied posé glisse en sens inverse.
        // En marche arrière, la phase tourne à l'envers : ça reste vrai sans changer le signe.
        float targetZ = s * stepLength * 0.5f;
        float lift = Mathf.Max(0f, c) * footLift * moveWeight;

        // En l'air : pieds repliés un peu vers l'avant
        targetZ = Mathf.Lerp(targetZ, 0.08f, airWeight);
        lift = Mathf.Lerp(lift, airTuck, airWeight);

        float ankleHeight = 0.06f;
        float targetY = -(hipHeight - ankleHeight - lift);

        float a = thighLength, b = shinLength;
        float d = Mathf.Clamp(Mathf.Sqrt(targetZ * targetZ + targetY * targetY), 0.05f, a + b - 0.001f);

        // Angles (loi des cosinus)
        float toTarget = Mathf.Atan2(targetZ, -targetY);                                   // angle de la cible depuis la verticale
        float hipInner = Mathf.Acos(Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f));
        float kneeInner = Mathf.Acos(Mathf.Clamp((a * a + b * b - d * d) / (2f * a * b), -1f, 1f));

        float hipPitch = -(toTarget + hipInner) * Mathf.Rad2Deg;   // cuisse vers l'avant
        float kneePitch = (Mathf.PI - kneeInner) * Mathf.Rad2Deg;  // tibia vers l'arrière (genou humain)
        float footPitch = -(hipPitch + kneePitch);                 // pied à plat

        leg.hip.localRotation = Quaternion.Euler(hipPitch, 0f, 0f);
        leg.knee.localRotation = Quaternion.Euler(kneePitch, 0f, 0f);
        leg.ankle.localRotation = Quaternion.Euler(footPitch, 0f, 0f);
    }

    // --- Construction des jambes provisoires ---
    private Leg BuildLeg(float side)
    {
        Leg leg = new Leg();
        leg.side = side;

        leg.hip = new GameObject(side < 0f ? "Hanche gauche" : "Hanche droite").transform;
        leg.hip.SetParent(legsRoot, false);
        leg.hip.localPosition = new Vector3(hipWidth * side, 0f, 0f);

        AddPart(leg.hip, PrimitiveType.Capsule, "Cuisse", new Vector3(0f, -thighLength * 0.5f, 0f), Vector3.zero,
                new Vector3(legThickness, thighLength * 0.5f, legThickness), legMaterial);

        leg.knee = new GameObject("Genou").transform;
        leg.knee.SetParent(leg.hip, false);
        leg.knee.localPosition = new Vector3(0f, -thighLength, 0f);

        AddPart(leg.knee, PrimitiveType.Capsule, "Tibia", new Vector3(0f, -shinLength * 0.5f, 0f), Vector3.zero,
                new Vector3(legThickness * 0.85f, shinLength * 0.5f, legThickness * 0.85f), legMaterial);

        leg.ankle = new GameObject("Cheville").transform;
        leg.ankle.SetParent(leg.knee, false);
        leg.ankle.localPosition = new Vector3(0f, -shinLength, 0f);

        AddPart(leg.ankle, PrimitiveType.Cube, "Pied", new Vector3(0f, -0.03f, 0.07f), Vector3.zero,
                new Vector3(0.11f, 0.07f, 0.26f), shoeMaterial);

        return leg;
    }

    private void AddPart(Transform parent, PrimitiveType type, string partName, Vector3 pos, Vector3 rot, Vector3 scale, Material mat)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = partName;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = pos;
        part.transform.localRotation = Quaternion.Euler(rot);
        part.transform.localScale = scale;

        Collider col = part.GetComponent<Collider>();
        if (col != null) Destroy(col); // aucune collision avec le joueur ni avec le monde

        Renderer rend = part.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.On; // les jambes projettent une ombre au sol
        }
    }

    private Material CreateMaterial(string matName, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        Material mat = new Material(shader);
        mat.name = matName;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.15f);
        return mat;
    }
}