using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>Player-facing, opt-in FPS display. Counts Update frames using real elapsed time, including pause menus.</summary>
public sealed class PigFpsCounter : MonoBehaviour
{
    public const string PreferenceKey="PigGame_ShowFps";
    private static PigFpsCounter instance;
    private static int savedVisibility=-1;
    private float elapsed;
    private int frames;
    private readonly GUIContent label=new GUIContent("FPS: ...");
    private GUIStyle style;
    public float FramesPerSecond {get;private set;}
    public static bool Visible
    {
        get {if(savedVisibility<0)savedVisibility=PlayerPrefs.GetInt(PreferenceKey,0)==1?1:0;return savedVisibility==1;}
        set
        {
            savedVisibility=value?1:0;PlayerPrefs.SetInt(PreferenceKey,savedVisibility);PlayerPrefs.Save();
            if(instance!=null)instance.ResetSample();
        }
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics(){instance=null;savedVisibility=-1;}
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if(instance!=null)return;
        var go=new GameObject("FPS Counter");DontDestroyOnLoad(go);go.AddComponent<PigFpsCounter>();
    }
    private void Awake()
    {
        if(instance!=null&&instance!=this){Destroy(gameObject);return;}
        instance=this;ResetSample();
    }
    private void OnDestroy(){if(instance==this)instance=null;}
    private void ResetSample(){elapsed=0;frames=0;FramesPerSecond=0;label.text="FPS: ...";}
    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        if(Keyboard.current!=null&&Keyboard.current.f7Key.wasPressedThisFrame)Visible=!Visible;
#elif ENABLE_LEGACY_INPUT_MANAGER
        if(Input.GetKeyDown(KeyCode.F7))Visible=!Visible;
#endif
        if(Visible)RecordFrame(Time.unscaledDeltaTime);
    }
    private void RecordFrame(float seconds)
    {
        if(seconds<=0||float.IsNaN(seconds)||float.IsInfinity(seconds))return;
        elapsed+=seconds;frames++;
        if(elapsed<.5f)return;
        FramesPerSecond=frames/elapsed;label.text="FPS: "+FramesPerSecond.ToString("0");elapsed=0;frames=0;
    }
    private void OnGUI()
    {
        if(!Visible)return;
        if(style==null)style=new GUIStyle(GUI.skin.label){fontSize=14,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Color.white}};
        Matrix4x4 matrix=GUI.matrix;Color color=GUI.color;int depth=GUI.depth;
        GUI.matrix=PigUI.Matrix;GUI.depth=-10000;
        Rect rect=new Rect(12,8,112,28);GUI.color=new Color(0,0,0,.72f);GUI.DrawTexture(rect,Texture2D.whiteTexture);
        GUI.color=Color.white;GUI.Label(rect,label,style);
        GUI.matrix=matrix;GUI.color=color;GUI.depth=depth;
    }
}
