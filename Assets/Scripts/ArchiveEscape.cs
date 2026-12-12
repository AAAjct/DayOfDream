using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Unity.AI.Navigation;

public class ArchiveEscape : MonoBehaviour
{
    public CharacterController player;
    public Camera view;
    public Light infrared;
    public NavMeshSurface floor;
    public NavMeshAgent anon;
    public Animator rig;
    public Renderer[] fuses;
    public Transform exit;
    public AudioSource footsteps, receiver;
    public Volume lens;

    enum Phase { Ready, Playing, Caught, Lost, Escaped, Paused }
    Phase phase;
    readonly Vector3[] route = { new(6,0,4), new(6,0,-5), new(-6,0,-4.7f), new(-6,0,4), new(0,0,6) };
    int waypoint, count;
    float yaw, pitch, gait, charge, pursuit, investigate, timer, stride, playerStep;
    Vector3 captureStart;
    bool night;
    string motion;
    Renderer target;
    bool atExit;
    AudioClip step, beep, impact, hiss;
    GUIStyle label;
    Font font;

    void Start()
    {
        floor.BuildNavMesh();
        step = Sound(.19f, 86, .36f);
        beep = Sound(.13f, 1050, .08f);
        impact = Sound(.9f, 49, .54f);
        hiss = Sound(3, 54, .23f);
        receiver.clip = hiss;
        receiver.loop = true;
        receiver.volume = .13f;
        receiver.Play();
        font = Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"}, 32);
        ResetRun();
    }

    static AudioClip Sound(float seconds, float frequency, float noise)
    {
        var data = new float[(int)(24000 * seconds)];
        var random = new System.Random(317);
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / 24000f, p = t / seconds;
            float envelope = seconds == 3 ? .24f : Mathf.Min(1,t*220) * Mathf.Pow(1-p, 3);
            data[i] = envelope * (.6f*Mathf.Sin(2*Mathf.PI*frequency*t) + noise*((float)random.NextDouble()*2-1));
        }
        var clip = AudioClip.Create("Archive",data.Length,1,24000,false);
        clip.SetData(data,0);
        return clip;
    }

    void ResetRun()
    {
        player.enabled = false;
        player.transform.position = new Vector3(0,.03f,-6.6f);
        player.enabled = true;
        anon.enabled = true;
        anon.Warp(new Vector3(0,0,6));
        anon.ResetPath();
        anon.transform.rotation = Quaternion.Euler(0,90,0);
        foreach (var fuse in fuses) fuse.gameObject.SetActive(true);
        waypoint = count = 0;
        pursuit = investigate = gait = yaw = pitch = timer = stride = playerStep = 0;
        charge = 1;
        target = null;
        atExit = false;
        SetNight(false);
        view.transform.SetLocalPositionAndRotation(Vector3.up*1.57f,Quaternion.identity);
        view.fieldOfView = 70;
        Animate("Idle");
        SetPhase(Phase.Ready);
    }

    void SetNight(bool enabled)
    {
        night = infrared.enabled = enabled;
        infrared.intensity = 13;
        lens.weight = enabled ? 1 : 0;
    }

    void SetPhase(Phase next)
    {
        phase = next;
        bool active = phase == Phase.Playing;
        Cursor.lockState = active ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !active;
        anon.isStopped = !active;
        rig.speed = next == Phase.Paused ? 0 : 1;
    }

    void Animate(string clip)
    {
        if (motion == clip) return;
        rig.CrossFadeInFixedTime(clip,.14f,0,0);
        motion = clip;
    }

    void Update()
    {
        var keys = Keyboard.current;
        var mouse = Mouse.current;
        if (keys == null || mouse == null) return;
        if (phase == Phase.Caught) { Capture(); return; }
        if (phase == Phase.Lost || phase == Phase.Escaped)
        {
            if (keys.rKey.wasPressedThisFrame) { ResetRun(); SetPhase(Phase.Playing); }
            return;
        }
        if (phase != Phase.Playing)
        {
            if (keys.enterKey.wasPressedThisFrame || mouse.leftButton.wasPressedThisFrame ||
                (phase == Phase.Paused && keys.escapeKey.wasPressedThisFrame)) SetPhase(Phase.Playing);
            return;
        }
        if (keys.escapeKey.wasPressedThisFrame) { SetPhase(Phase.Paused); return; }
        float dt = Time.deltaTime;
        Vector2 delta = mouse.delta.ReadValue();
        yaw += delta.x*.095f;
        pitch = Mathf.Clamp(pitch-delta.y*.095f,-82,82);
        Vector3 input = new Vector3((keys.dKey.isPressed?1:0)-(keys.aKey.isPressed?1:0),0,
            (keys.wKey.isPressed?1:0)-(keys.sKey.isPressed?1:0)).normalized;
        bool crouch = keys.leftCtrlKey.isPressed;
        bool run = !crouch && keys.leftShiftKey.isPressed && input.sqrMagnitude > 0;
        float speed = crouch ? 1.25f : run ? 4.7f : 2.55f;
        player.Move((Quaternion.Euler(0,yaw,0)*input*speed - Vector3.up*2)*dt);
        gait += input.magnitude*speed*dt*4;
        var cam = view.transform;
        float height = (crouch ? 1 : 1.57f) + input.magnitude*.024f*Mathf.Sin(gait);
        cam.localPosition = Vector3.up*Mathf.Lerp(cam.localPosition.y,height,14*dt);
        cam.localRotation = Quaternion.Euler(pitch,yaw,0);
        if (input.sqrMagnitude > 0 && (playerStep -= dt*speed) <= 0)
        {
            playerStep = 1.55f;
            receiver.PlayOneShot(step,crouch?.45f:run?3:1.4f);
        }
        if (keys.fKey.wasPressedThisFrame && (night || charge > .1f))
        {
            SetNight(!night);
            receiver.PlayOneShot(beep,1.3f);
        }
        charge = Mathf.Clamp01(charge + dt*(night ? -.041f : .026f));
        if (charge <= 0) SetNight(false);
        Interact(keys.eKey.wasPressedThisFrame);
        if (phase == Phase.Playing) Hunt(run);
    }

    bool Near(Vector3 point)
    {
        var cam = view.transform;
        Vector3 d = point-cam.position;
        return d.magnitude < 2.1f && Vector3.Dot(cam.forward,d.normalized) > .74f &&
            !Physics.Linecast(cam.position,point,1 << 0);
    }

    void Interact(bool use)
    {
        target = null;
        foreach (var f in fuses)
            if (f.gameObject.activeSelf && Near(f.bounds.center)) target = f;
        atExit = Near(exit.position);
        if (!use) return;
        if (target)
        {
            target.gameObject.SetActive(false);
            target = null;
            count++;
            receiver.PlayOneShot(beep,3);
            investigate = 5;
            anon.SetDestination(player.transform.position);
        }
        else if (atExit && count == fuses.Length)
        {
            receiver.PlayOneShot(impact,2);
            SetPhase(Phase.Escaped);
        }
    }

    void Hunt(bool noisy)
    {
        float dt = Time.deltaTime;
        Vector3 d = player.transform.position-anon.transform.position;
        float distance = d.magnitude;
        if (night) infrared.intensity = Mathf.Clamp(distance*distance,1.2f,13);
        bool clear = !Physics.Linecast(anon.transform.position+Vector3.up*1.5f,view.transform.position,1 << 0);
        bool sees = clear && distance < 10 && (distance < 2.1f || Vector3.Dot(d.normalized,anon.transform.forward) > .48f);
        if (clear && distance < 1.04f)
        {
            SetPhase(Phase.Caught);
            captureStart = view.transform.position;
            timer = 0;
            anon.transform.forward = Vector3.ProjectOnPlane(d,Vector3.up).normalized;
            Animate("Capture");
            receiver.PlayOneShot(impact,5);
            return;
        }
        pursuit = sees ? 2.2f : pursuit-dt;
        investigate -= dt;
        if (sees || (noisy && distance<8))
        {
            anon.SetDestination(player.transform.position);
            investigate = 5;
        }
        anon.speed = pursuit > 0 ? 3.45f : 1.42f;
        if (!anon.pathPending && anon.remainingDistance < .38f && investigate <= 0)
        {
            anon.SetDestination(route[waypoint]);
            waypoint = (waypoint+1)%route.Length;
        }
        float velocity = anon.velocity.magnitude;
        Animate(velocity < .16f ? "Search" : pursuit > 0 ? "Run" : "Walk");
        if (velocity > .1f && (stride -= dt*velocity) <= 0)
        {
            footsteps.PlayOneShot(step);
            stride = pursuit > 0 ? 1.12f : .71f;
        }
    }

    void Capture()
    {
        timer += Time.deltaTime;
        var cam = view.transform;
        var face = anon.transform.position+Vector3.up*1.51f;
        float reach = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,.88f,timer));
        float pull = Mathf.SmoothStep(0,1,Mathf.InverseLerp(.91f,1.62f,timer));
        cam.position = Vector3.Lerp(captureStart,face+anon.transform.forward*.82f-Vector3.up*.09f,reach);
        infrared.intensity = .65f;
        cam.rotation = Quaternion.Slerp(cam.rotation,Quaternion.LookRotation(face-cam.position) *
            Quaternion.Euler(8*reach,0,-38*pull),Time.deltaTime*14);
        view.fieldOfView = 70-25*pull;
        if (timer > 1.68f) SetPhase(Phase.Lost);
    }

    void Text(string text,float x,float y,int size,TextAnchor anchor,Color color)
    {
        label.fontSize = size;
        label.alignment = anchor;
        label.normal.textColor = color;
        GUI.Label(new Rect(x,y,1200,size*1.8f),text,label);
    }

    void OnGUI()
    {
        if (!font) return;
        label ??= new GUIStyle {font=font};
        float scale = Mathf.Min(Screen.width/1280f,Screen.height/720f);
        GUI.matrix = Matrix4x4.TRS(new Vector3(Screen.width/2f,Screen.height/2f),Quaternion.identity,Vector3.one*scale);
        Color white = new(.9f,.94f,.88f), red = new(1,.28f,.2f);
        if (phase == Phase.Playing || phase == Phase.Caught)
        {
            Text("● REC", -592,-324,22,TextAnchor.MiddleLeft,red);
            Text((night?"IR   ":"")+"DV  "+Mathf.CeilToInt(charge*100)+"%",-608,-324,21,TextAnchor.MiddleRight,white);
            Text("保险丝   "+count+" / 2",-592,282,20,TextAnchor.MiddleLeft,white);
            if (phase == Phase.Playing)
            {
                string hint = target ? "E   取下保险丝" : atExit ? (count==2 ? "E   开门逃离" : "出口断电") : "·";
                Text(hint,-600,target||atExit?146:-17,20,TextAnchor.MiddleCenter,white);
            }
            return;
        }
        GUI.color = new Color(.01f,.016f,.022f,phase==Phase.Lost?.98f:.65f);
        GUI.DrawTexture(new Rect(-3000,-3000,6000,6000),Texture2D.whiteTexture);
        GUI.color = Color.white;
        string title = phase switch {Phase.Lost=>"信号中断",Phase.Escaped=>"已逃离录像馆",Phase.Paused=>"暂停",_=>"深夜录像馆"};
        bool menu = phase==Phase.Ready || phase==Phase.Paused;
        Text("DAY OF DREAM     /     TAPE  01",-600,-144,19,TextAnchor.MiddleCenter,red);
        Text(title,-600,-100,56,TextAnchor.MiddleCenter,white);
        if (menu)
        {
            Text("找回两侧库房的保险丝，打开红灯下的出口。",-600,20,22,TextAnchor.MiddleCenter,white);
            Text("WASD 移动     Shift 跑步     Ctrl 蹲行     F 夜视     E 交互     Esc 暂停",-600,78,18,TextAnchor.MiddleCenter,white);
        }
        Text(menu ? "点击继续" : "R   重新开始",-600,151,21,TextAnchor.MiddleCenter,white);
        Text("Anon 模型   ·   很ying的哈呵",-600,300,15,TextAnchor.MiddleCenter,white);
    }

    void OnDestroy()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Destroy(step); Destroy(beep); Destroy(impact); Destroy(hiss); Destroy(font);
    }
}
