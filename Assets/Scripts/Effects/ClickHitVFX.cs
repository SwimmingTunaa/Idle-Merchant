using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Click-hit feedback: pixel spark burst on every damaging click, crack-star +
/// debris on the kill blow, mob squash, and a short global hit-stop on kills.
/// Particles are two code-configured ParticleSystems (square quads, no per-particle
/// GameObjects, nothing to pool). Add once to the scene.
/// </summary>
public class ClickHitVFX : MonoBehaviour
{
    public static ClickHitVFX Instance { get; private set; }

    [Header("Feel")]
    [Tooltip("Freeze the game ~45ms on a kill blow. Kills only — per-click hit-stop at 10 cps would freeze half of real time.")]
    [SerializeField] private bool killHitStop = true;
    [SerializeField] private float hitStopSeconds = 0.045f;
    [SerializeField] private bool squashOnHit = true;

    [Header("Colours")]
    [SerializeField] private Color sparkGold = new Color(0.941f, 0.706f, 0.161f);
    [SerializeField] private Color sparkWhite = new Color(0.988f, 0.965f, 0.910f);
    [SerializeField] private Color starRed = new Color(0.847f, 0.392f, 0.235f);
    // ponytail: fixed debris palette; per-mob colours via MobDef when mobs diversify
    [SerializeField] private Color debrisLight = new Color(0.392f, 0.627f, 0.314f);
    [SerializeField] private Color debrisDark = new Color(0.247f, 0.439f, 0.188f);

    private ParticleSystem sparks;   // no gravity: hit sparks + crack star + absorb pops
    private ParticleSystem debris;   // gravity: kill chunks
    private ParticleSystem ring;      // no gravity, own system so a new click can Clear() just the ring
    private ParticleSystem shockRing; // expanding damage-AOE ring, white -> red fade over its own lifetime
    private bool stopping;
    private readonly List<(AdventurerAgent unit, string extra)> pendingPromotions = new();

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        sparks = CreateSystem("Sparks", gravity: 0f);
        debris = CreateSystem("Debris", gravity: 1.6f);
        ring = CreateSystem("VacuumRing", gravity: 0f);

        shockRing = CreateSystem("ShockRing", gravity: 0f);
        var col = shockRing.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(sparkWhite, 0f), new GradientColorKey(starRed, 0.45f), new GradientColorKey(starRed, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        col.color = new ParticleSystem.MinMaxGradient(grad);
    }

    void Start()
    {
        if (UIManager.Instance != null) UIManager.Instance.OnWorldInputBlockedChanged += OnWorldBlockChanged;
    }

    void OnDestroy()
    {
        if (UIManager.Instance != null) UIManager.Instance.OnWorldInputBlockedChanged -= OnWorldBlockChanged;
        if (Instance == this) Instance = null;
    }

    private ParticleSystem CreateSystem(string name, float gravity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = gravity;
        main.maxParticles = 256;
        main.startSize = 0.14f;

        var emission = ps.emission;
        emission.enabled = false;   // Emit() only

        var shape = ps.shape;
        shape.enabled = false;

        // Square pixel quads: default-sprite shader on a solid white texture
        var psr = ps.GetComponent<ParticleSystemRenderer>();
        psr.material = new Material(Shader.Find("Sprites/Default")) { mainTexture = Texture2D.whiteTexture };
        psr.sortingOrder = 10000;   // above EntitySortingManager's ranges (2000-8000), under UI
        psr.renderingLayerMask |= HoverOutlineFeature.OverlayRenderingLayer;   // and above the entity outline

        ps.Play();
        return ps;
    }

    private void Emit(ParticleSystem ps, Vector3 pos, Vector3 velocity, Color color, float life, float size)
    {
        var p = new ParticleSystem.EmitParams
        {
            position = pos,
            velocity = velocity,
            startColor = color,
            startLifetime = life,
            startSize = size,
        };
        ps.Emit(p, 1);
    }

    /// <summary>Spark burst at the click point + squash on the struck mob. Every damaging click.</summary>
    public void PlayHit(Vector3 hitPos, Transform mob)
    {
        hitPos.z = 0f;   // cursor world pos arrives at raw camera z — pin to the gameplay plane
        SfxManager.Instance?.Play(SfxId.ClickHit);
        for (int i = 0; i < 6; i++)
        {
            float a = Mathf.PI * 2f * i / 6f + Random.Range(-0.25f, 0.25f);
            var v = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * Random.Range(1.8f, 2.6f);
            Emit(sparks, hitPos, v, i % 2 == 0 ? sparkGold : sparkWhite, Random.Range(0.16f, 0.24f), 0.22f);
        }

        if (squashOnHit && mob != null)
        {
            var squash = mob.GetComponent<HitSquash>();
            if (squash == null) squash = mob.gameObject.AddComponent<HitSquash>();
            squash.Play();
        }
    }

    /// <summary>Crack star + heavy debris + optional hit-stop. Kill blows only.</summary>
    public void PlayKill(Vector3 mobPos)
    {
        mobPos.z = 0f;
        SfxManager.Instance?.Play(SfxId.Kill);
        // crack star: 8 fast rays, white core aging handled by two waves (white then red)
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.PI * 2f * i / 8f;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Emit(sparks, mobPos, dir * 4.2f, sparkWhite, 0.10f, 0.26f);
            Emit(sparks, mobPos, dir * 2.6f, starRed, 0.16f, 0.22f);
        }
        Emit(sparks, mobPos, Vector3.zero, sparkWhite, 0.07f, 0.7f);   // centre flash

        // big debris: mob-coloured chunks with gravity
        for (int i = 0; i < 7; i++)
        {
            var v = new Vector3(Random.Range(-2.2f, 2.2f), Random.Range(2.2f, 4.2f), 0f);
            Emit(debris, mobPos, v, i % 2 == 0 ? debrisLight : debrisDark, Random.Range(0.55f, 0.85f), Random.Range(0.22f, 0.38f));
        }

        if (killHitStop) StartCoroutine(HitStop());
    }

    /// <summary>White pickup-radius ring collapsing to the click point. One ring at a time:
    /// a new click clears any ring mid-collapse. Particles converge and die at ~25% radius
    /// so they never clump into a blob at the centre.</summary>
    public void PlayVacuumRing(Vector3 center, float radius)
    {
        center.z = 0f;   // cursor world pos arrives at raw camera z — pin to the gameplay plane
        ring.Clear();

        const float duration = 0.18f;
        int count = Mathf.Clamp(Mathf.RoundToInt(radius * 40f), 20, 64);
        float travel = radius * 0.75f;
        for (int i = 0; i < count; i++)
        {
            float a = Mathf.PI * 2f * i / count;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Emit(ring, center + dir * radius, -dir * (travel / duration), sparkWhite, duration, 0.18f);
        }
    }

    /// <summary>Expanding ring matching the damage-AOE shockwave: grows from the click point
    /// to the full radius over the shockwave's own duration, white fading to red. One ring at
    /// a time — a new shockwave replaces any ring still expanding.</summary>
    public void PlayShockRing(Vector3 center, float radius, float duration)
    {
        center.z = 0f;
        shockRing.Clear();

        int count = Mathf.Clamp(Mathf.RoundToInt(radius * 40f), 24, 72);
        const float startR = 0.15f;
        float speed = (radius - startR) / Mathf.Max(duration, 0.05f);
        for (int i = 0; i < count; i++)
        {
            float a = Mathf.PI * 2f * i / count;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            Emit(shockRing, center + dir * startR, dir * speed, sparkWhite, duration * 1.15f, 0.2f);
        }
    }

    /// <summary>Tiny 4-spark pop where a vacuumed loot piece reaches the cursor.</summary>
    public void PlayAbsorb(Vector3 pos)
    {
        pos.z = 0f;
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.PI * 0.5f * i + Mathf.PI * 0.25f;
            var v = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 1.4f;
            Emit(sparks, pos, v, sparkWhite, 0.13f, 0.18f);
        }
    }

    /// <summary>Warrior cleave: a quick white slash arc sweeping across the primary target, opening toward facing (±1).</summary>
    public void PlayCleave(Vector3 pos, float facing)
    {
        pos.z = 0f;
        const int n = 11;
        for (int i = 0; i < n; i++)
        {
            // arc over the top from back to front; later points live longer so it reads as a sweep
            float a = Mathf.Lerp(2.6f, -0.5f, i / (n - 1f));
            var dir = new Vector3(Mathf.Cos(a) * facing, Mathf.Sin(a), 0f);
            Emit(sparks, pos + dir * 0.75f, dir * 0.9f, i % 3 == 0 ? sparkGold : sparkWhite, 0.12f + i * 0.012f, 0.24f);
        }
    }

    /// <summary>Faint dust puff / dash after-image speck (Rogue pursuit). Small grey squares that drift up and fade.</summary>
    public void PlayDust(Vector3 pos, int count = 5)
    {
        pos.z = 0f;
        var dust = new Color(0.78f, 0.72f, 0.62f, 0.55f);
        for (int i = 0; i < count; i++)
        {
            var v = new Vector3(Random.Range(-0.8f, 0.8f), Random.Range(0.2f, 0.9f), 0f);
            Emit(sparks, pos + new Vector3(Random.Range(-0.15f, 0.15f), 0f, 0f), v, dust, Random.Range(0.22f, 0.32f), Random.Range(0.12f, 0.2f));
        }
    }

    // ── Promotion: the world half of the promote fx (the Roster plays the in-book half). Queued while a panel
    // covers the world, played when it clears — i.e. as the book closes — so the player actually sees it.

    /// <summary>Gold pillar + glow + class-name float on a freshly promoted unit; <paramref name="extra"/> floats after it ("Off to Depth N!").</summary>
    public void QueuePromotion(AdventurerAgent unit, string extra = null)
    {
        if (unit == null) return;
        pendingPromotions.Add((unit, extra));
        if (UIManager.Instance == null || !UIManager.Instance.IsBlockingWorldInput) OnWorldBlockChanged(false);
    }

    // Dismissed heroes wait (paused, off the roster) for the book to close, then get flung off the screen's nearer side.
    private readonly List<AdventurerAgent> pendingYeets = new();

    public void QueueYeet(AdventurerAgent unit)
    {
        pendingYeets.Add(unit);
        if (UIManager.Instance == null || !UIManager.Instance.IsBlockingWorldInput) OnWorldBlockChanged(false);
    }

    private IEnumerator PlayYeets(AdventurerAgent[] list)
    {
        yield return null;   // let the book's close settle the camera
        foreach (var unit in list)
        {
            if (unit == null || !unit.gameObject.activeInHierarchy) continue;
            var cam = Camera.main;
            var vp = cam != null ? cam.WorldToViewportPoint(unit.transform.position) : new Vector3(0.5f, 0.5f);
            if (vp.x < 0f || vp.x > 1f || vp.y < 0f || vp.y > 1f)
            {
                CameraScrollController.Instance?.JumpTo(unit.transform.position);
                yield return new WaitForSecondsRealtime(0.4f);
            }
            StartCoroutine(Yeet(unit));
            yield return new WaitForSecondsRealtime(0.3f);
        }
    }

    private IEnumerator Yeet(AdventurerAgent unit)
    {
        var cam = Camera.main;
        Vector3 p = unit.transform.position;
        float side = cam != null && p.x < cam.transform.position.x ? -1f : 1f;
        float vx = side * Random.Range(14f, 18f), vy = Random.Range(22f, 26f), spin = -side * 900f, angle = 0f;
        PlayDust(p, 8);
        SfxManager.Instance?.Play(SfxId.PaperSlide);   // ponytail: placeholder whoosh until a real one is generated
        // Real time with a capped step: the same pace at 1-4x game speed, and a hitch frame can't skip the rise
        for (float t = 0f, dt = 0f; t < 3f; t += dt)
        {
            if (unit == null || !unit.gameObject.activeInHierarchy) yield break;
            dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
            vy -= 30f * dt;   // lighter than the carry drop's 60: a long arc that clears the screen
            p += new Vector3(vx, vy, 0f) * dt;
            angle += spin * dt;
            unit.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, 0f, angle));
            if (cam != null && t > 0.3f)
            {
                var v = cam.WorldToViewportPoint(p);
                if (v.x < -0.15f || v.x > 1.15f || v.y > 1.3f || v.y < -0.3f) break;
            }
            yield return null;
        }
        if (unit == null) yield break;
        unit.transform.rotation = Quaternion.identity;
        unit.SetCarried(false);
        unit.despawnQuietly = true;
        unit.Despawn();
    }

    private void OnWorldBlockChanged(bool blocking)
    {
        if (!blocking && pendingYeets.Count > 0)
        {
            StartCoroutine(PlayYeets(pendingYeets.ToArray()));
            pendingYeets.Clear();
        }
        if (blocking || pendingPromotions.Count == 0) return;
        StartCoroutine(PlayPromotions(pendingPromotions.ToArray()));
        pendingPromotions.Clear();
    }

    private IEnumerator PlayPromotions((AdventurerAgent unit, string extra)[] list)
    {
        foreach (var (unit, extra) in list)
        {
            // moved or dismissed again before the book closed → that instance is gone
            if (unit == null || !unit.gameObject.activeInHierarchy) continue;
            StartCoroutine(PlayPromotion(unit));
            if (extra != null) StartCoroutine(FloatLater(unit, extra, 0.7f));
            yield return new WaitForSecondsRealtime(0.25f);
        }
    }

    private IEnumerator PlayPromotion(AdventurerAgent unit)
    {
        SfxManager.Instance?.Play(SfxId.MilestoneDing);   // ponytail: placeholder until a promotion chime exists
        if (unit.TryGetComponent<Health>(out var hp)) hp.Flash(sparkGold, 0.45f);
        DamageNumberManager.Instance?.ShowText($"{unit.ClassName}!", unit.transform, sparkGold);
        // pillar: three waves of gold / white squares streaming up a column from the feet
        for (int wave = 0; wave < 3; wave++)
        {
            if (unit == null) yield break;
            var feet = unit.transform.position; feet.z = 0f;
            for (int i = 0; i < 22; i++)
            {
                var p = feet + new Vector3(Random.Range(-0.45f, 0.45f), Random.Range(0f, 1.6f), 0f);
                Emit(sparks, p, new Vector3(0f, Random.Range(5f, 10f), 0f), i % 3 == 0 ? sparkWhite : sparkGold, Random.Range(0.4f, 0.75f), Random.Range(0.2f, 0.34f));
            }
            if (wave == 0)   // ground burst: sparks skidding out along the floor
                for (int i = 0; i < 12; i++)
                    Emit(debris, feet, new Vector3((i % 2 == 0 ? 1f : -1f) * Random.Range(1.5f, 3.5f), Random.Range(1f, 2.6f), 0f), sparkGold, Random.Range(0.4f, 0.6f), 0.2f);
            yield return new WaitForSeconds(0.1f);
        }
    }

    private IEnumerator FloatLater(AdventurerAgent unit, string text, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        if (unit != null && unit.gameObject.activeInHierarchy)
            DamageNumberManager.Instance?.ShowText(text, unit.transform, new Color(0.45f, 0.85f, 0.3f));
    }

    private IEnumerator HitStop()
    {
        // Respect pause (timescale 0) and the 1/2/3 speed keys: restore whatever was set.
        if (stopping || Time.timeScale <= 0f) yield break;
        stopping = true;
        float prev = Time.timeScale;
        Time.timeScale = 0f;
        yield return new WaitForSecondsRealtime(hitStopSeconds);
        // Only restore if nothing else (pause menu) grabbed the timescale meanwhile
        if (Time.timeScale == 0f && !(GameManager.Instance != null && GameManager.Instance.IsPaused)) Time.timeScale = prev;
        stopping = false;
    }
}

/// <summary>
/// Tiny squash-and-stretch tween on an entity's sprite child. Added on demand by
/// ClickHitVFX; restores scale on disable so pooled mobs never respawn squashed.
/// </summary>
public class HitSquash : MonoBehaviour
{
    private Transform target;
    private Vector3 baseScale;
    private float t = 1f;

    public void Play()
    {
        if (target == null)
        {
            var sr = GetComponentInChildren<SpriteRenderer>();
            if (sr == null) return;
            target = sr.transform;
            baseScale = target.localScale;
        }
        t = 0f;
    }

    void LateUpdate()
    {
        if (target == null || t >= 1f) return;
        t = Mathf.Min(1f, t + Time.deltaTime / 0.09f);
        float k = 1f - t;
        target.localScale = new Vector3(baseScale.x * (1f + 0.15f * k), baseScale.y * (1f - 0.22f * k), baseScale.z);
    }

    void OnDisable()
    {
        if (target != null) target.localScale = baseScale;
        t = 1f;
    }
}
