using UnityEngine;
using System.Collections.Generic;

// Stage 5, built before the deferred Mud Farm: an old-film city with playable tall buildings.
public partial class BlitzIslandGenerator
{
    private static readonly Vector2 BoroughCenter = new Vector2(20f,-35f);
    private const float BoroughGround = 12f;
    private float BoroughScale => propScale/.45f;
    private Material boroughStone,boroughLight,boroughDark,boroughRoad,boroughPaving,boroughMetal,boroughWhite;
    private readonly Dictionary<Material,Material> boroughGrays = new Dictionary<Material,Material>();
    // Local metres: x, z, storeys. Front and back doors provide routes through every building.
    private static readonly Vector3[] BoroughBlocks = {
        new Vector3(-31,29,15),new Vector3(31,-29,12),new Vector3(-31,-29,10),new Vector3(31,29,6),
        new Vector3(-31,87,8),new Vector3(31,87,9),new Vector3(-31,-87,3),new Vector3(31,-87,5),
        new Vector3(-93,29,7),new Vector3(-93,-29,4),new Vector3(93,29,8),new Vector3(93,-29,6)
    };
    private static readonly string[] BoroughNames = {"Boss Headquarters","Silverline Tower","Grand Hotel","Boss Bank",
        "Argent Apartments","Crown Offices","Bijou Theater","Evening Gazette","West Exchange","Corner Diner","East Tower","Monochrome Suites"};
    private float ApplyBoroughTerrain(float x,float z,float original)
    {
        float dx=Mathf.Abs((x-BoroughCenter.x)*mapScale/BoroughScale)/130f;
        float dz=Mathf.Abs((z-BoroughCenter.y)*mapScale/BoroughScale)/120f;
        float weight=1f-Mathf.SmoothStep(0,1,Mathf.Clamp01((Mathf.Max(dx,dz)-1f)/.20f));
        return Mathf.Lerp(original,BoroughGround,weight);
    }
    private void BuildGrayscaleBorough()
    {
        Material Gray(float value,float shine=.12f)=>CreateMat(new Color(value,value,value),shine);
        boroughStone=Gray(.49f);boroughLight=Gray(.70f);boroughDark=Gray(.25f);boroughRoad=Gray(.12f);
        boroughPaving=Gray(.40f);boroughMetal=Gray(.18f,.35f);boroughWhite=Gray(.90f);
        boroughGrays.Clear();
        Transform root=new GameObject("GrayscaleBorough").transform;root.SetParent(mapRoot,false);
        root.localPosition=new Vector3(BoroughCenter.x*mapScale,BoroughGround*propScale,BoroughCenter.y*mapScale);
        root.localScale=Vector3.one*BoroughScale;
        GrayBox(root,"Borough_PavedDistrict",new Vector3(0,.015f,0),new Vector3(244,.03f,228),boroughPaving);
        foreach(float x in new[]{-62f,0f,62f})
        {
            GrayBox(root,"Borough_Avenue",new Vector3(x,.04f,0),new Vector3(12,.04f,228),boroughRoad);
            foreach(float side in new[]{-1f,1f})GrayBox(root,"Borough_Curb",new Vector3(x+side*6.3f,.075f,0),new Vector3(.45f,.15f,228),boroughLight);
            for(int z=-108;z<=108;z+=9)
                if(Mathf.Abs(z)>10&&Mathf.Abs(Mathf.Abs(z)-58)>10) GrayBox(root,"Borough_LaneDash",new Vector3(x,.07f,z),new Vector3(.2f,.015f,3.8f),boroughWhite,false);
        }
        foreach(float z in new[]{-58f,0f,58f})
        {
            GrayBox(root,"Borough_CrossStreet",new Vector3(0,.045f,z),new Vector3(244,.045f,12),boroughRoad);
            // Curbs are split at avenues so intersections have no ridges across them.
            foreach(float x in new[]{-93f,-31f,31f,93f})foreach(float side in new[]{-1f,1f})
                GrayBox(root,"Borough_CrossCurb",new Vector3(x,.075f,z+side*6.3f),new Vector3(48,.15f,.45f),boroughLight);
        }
        // Zebra crossings and iron lamps frame the intersections.
        foreach(float x in new[]{-62f,0f,62f})foreach(float z in new[]{-58f,0f,58f})
        {
            for(int stripe=-4;stripe<=4;stripe++)foreach(float side in new[]{-1f,1f})
                GrayBox(root,"Borough_Crosswalk",new Vector3(x+stripe*1.1f,.08f,z+side*9),new Vector3(.6f,.02f,3.3f),boroughWhite,false);
            foreach(float side in new[]{-1f,1f})GrayLamp(root,new Vector3(x+side*9,0,z+side*12));
        }
        for(int i=0;i<BoroughBlocks.Length;i++)BuildBoroughTower(i);
        ConnectBoroughRoofs();

        // Four corner squares keep the district from becoming one unbroken wall of towers.
        foreach(float x in new[]{-93f,93f})foreach(float z in new[]{-87f,87f})
        {
            GrayBox(root,"Borough_Plaza",new Vector3(x,.055f,z),new Vector3(40,.07f,38),boroughLight);
            GrayBox(root,"Borough_MonumentPlinth",new Vector3(x,1,z),new Vector3(5,2,5),boroughDark);
            GrayBox(root,"Borough_ArtDecoMonument",new Vector3(x,4.5f,z),new Vector3(1.8f,5,1.8f),boroughStone);
            GrayBox(root,"Borough_MonumentCrown",new Vector3(x,7.3f,z),new Vector3(3,.5f,3),boroughWhite);
            foreach(float side in new[]{-1f,1f})
            {
                GrayBench(root,new Vector3(x+side*12,0,z),side*90);
                GrayBox(root,"Borough_StonePlanter",new Vector3(x+side*12,.65f,z+12),new Vector3(4,1.3f,2),boroughDark);
            }
            CreateLootChest(root,new Vector3(x+6,.18f,z+3));poiOutdoorChestCount++;
        }
        foreach(float z in new[]{-90f,-28f,29f,88f})
        {
            GraySedan(root,new Vector3(4.6f,0,z),0);
            GraySedan(root,new Vector3(-66.6f,0,z),180);
        }
        // Alley cover is placed at block edges, clear of every front and rear entrance.
        for(int i=0;i<BoroughBlocks.Length;i++)
        {
            Vector3 b=BoroughBlocks[i];
            GrayBox(root,"Borough_AlleyDumpster",new Vector3(b.x+17,.8f,b.y+7),new Vector3(3,1.6f,1.8f),boroughMetal);
            GrayBox(root,"Borough_AlleyCrates",new Vector3(b.x-17,.65f,b.y-8),new Vector3(2.3f,1.3f,2.3f),boroughStone);
        }
        RedistributeBoroughLoot(root);
        GrayText(root,"GRAYSCALE BOROUGH",new Vector3(0,8,-115),2.4f);
        foreach(float x in new[]{-17f,17f})GrayBox(root,"Borough_EntrancePost",new Vector3(x,4,-115),new Vector3(.8f,8,.8f),boroughMetal);
        GrayBox(root,"Borough_EntranceSign",new Vector3(0,8,-114.7f),new Vector3(35,3,.4f),boroughDark);
        Debug.Log("[GrayscaleBorough] Two fully explorable towers, distinct public interiors, sealed skyline floors, side entrances and a low rooftop connection.");
    }
    private void BuildBoroughTower(int index)
    {
        Vector3 block=BoroughBlocks[index];int silhouetteStories=(int)block.z;
        bool fullTower=index==0||index==2;
        bool lowRoof=index==4||index==5;
        int stories=fullTower?silhouetteStories:lowRoof?2:1;
        bool sealedUpper=!fullTower&&!lowRoof&&index!=9;
        bool bespoke=index==0||index==2||index==3||index==6||index==9;
        Vector2 p=BoroughCenter+new Vector2(block.x,block.y)*BoroughScale/mapScale;
        float w=index==0?28f:24f,l=24f;
        float yaw=block.y>0?180f:0f;
        string name="Borough_"+BoroughNames[index].Replace(" ","");
        Material wall=index%3==0?boroughLight:index%3==1?boroughStone:boroughDark;
        CreateFortniteHouse(p,new Vector2(w/.9f,l/.9f),8f,yaw,wall,boroughDark,name,
            hasPorch:false,hasChimney:false,stories:stories,maxChests:fullTower?6:3,roofAccess:!sealedUpper,chestEveryNStories:4,roofChest:!sealedUpper,
            openPlan:bespoke,sideEntrance:index==2||index==6||index==9);
        Transform tower=mapRoot.Find(name);
        // Remap only this building's construction materials, preserving interactive loot colors.
        foreach(Renderer renderer in tower.GetComponentsInChildren<Renderer>())
        {
            if(renderer.GetComponentInParent<PigLootChest>()!=null)continue;
            Material original=renderer.sharedMaterial;
            if(original==null)continue;
            if(!boroughGrays.TryGetValue(original,out Material gray))
            {
                Color c=original.color;float v=c.grayscale;
                gray=CreateMat(new Color(v,v,v),.16f);boroughGrays[original]=gray;
            }
            renderer.sharedMaterial=gray;
        }
        // Existing building dimensions follow propScale; decorative details below use the same frame.
        float ws=w*BoroughScale,ls=l*BoroughScale;
        float storyHeight=Mathf.Max(MIN_STORY_HEIGHT,8.8f*propScale);
        BuildingFrame frame=MakeBuildingFrame(ws,ls,storyHeight,stories,true);
        float roofY=frame.StoryY(stories);
        if(sealedUpper)
        {
            float upperHeight=(silhouetteStories-stories)*(storyHeight+frame.slabT);
            GrayBox(tower,"Borough_SealedUpperStoreys",new Vector3(0,roofY+upperHeight*.5f,0),new Vector3(ws,upperHeight,ls),wall);
            GrayBox(tower,"Borough_UpperFloorClosureSign",new Vector3(0,3,ls*.5f+.2f),new Vector3(5,.5f,.1f),boroughMetal,false);
            roofY+=upperHeight;
        }
        BuildBoroughIdentity(tower,index,ws,ls,roofY);
        BuildBoroughInterior(tower,index);
        for(int k=1;k<=((sealedUpper)?silhouetteStories:stories);k++)
        {
            float y=frame.StoryY(k)-.12f;
            foreach(float side in new[]{-1f,1f})
            {
                GrayBox(tower,"Borough_Cornice",new Vector3(0,y,side*(ls*.5f+.10f)),new Vector3(ws+.5f,.22f,.3f),boroughLight,false);
                GrayBox(tower,"Borough_SideCornice",new Vector3(side*(ws*.5f+.10f),y,0),new Vector3(.3f,.22f,ls+.5f),boroughLight,false);
            }
        }
        foreach(float x in new[]{-1f,1f})foreach(float z in new[]{-1f,1f})
            GrayBox(tower,"Borough_VerticalPier",new Vector3(x*(ws*.5f+.12f),roofY*.5f,z*(ls*.5f-.35f)),new Vector3(.55f,roofY,.65f),boroughStone,false);
        // Setback crowns give the tallest towers distinct silhouettes without blocking the roof ramp or chest.
        if(silhouetteStories>=8)
        {
            float crownHeight=index==0?3f:1.8f;
            for(int tier=0;tier<3;tier++)
                GrayBox(tower,"Borough_SetbackCrown",new Vector3(0,roofY+crownHeight*(tier+.5f),-ls*.27f),
                    new Vector3((9-tier*2)*BoroughScale,crownHeight,(5-tier)*BoroughScale),tier%2==0?boroughLight:boroughStone);
            if(index==0)GrayBox(tower,"Borough_HQSpire",new Vector3(0,roofY+13,-ls*.27f),new Vector3(.5f,8,.5f),boroughMetal);
        }
        GrayBox(tower,"Borough_ShopSign",new Vector3(0,3.4f,ls*.5f+.35f),new Vector3(ws*.72f,1.15f,.25f),boroughMetal,false);
        // Text faces out of the building's +Z front, opposite the default TextMesh facing.
        GrayText(tower,BoroughNames[index].ToUpperInvariant(),new Vector3(0,3.4f,ls*.5f+.50f),1.05f,180f);
        if(index==6)
        {
            GrayBox(tower,"Borough_TheaterMarquee",new Vector3(0,3,ls*.5f+1.5f),new Vector3(15,.45f,3.2f),boroughWhite);
            GrayBox(tower,"Borough_VerticalCinemaSign",new Vector3(ws*.5f-.5f,8,ls*.5f+.6f),new Vector3(2.4f,8,.6f),boroughMetal,false);
            GrayText(tower,"B\nI\nJ\nO\nU",new Vector3(ws*.5f-.5f,8,ls*.5f+.95f),1.6f,180f);
        }
    }
    private GameObject GrayBox(Transform parent,string name,Vector3 position,Vector3 size,Material material,bool solid=true)
    {
        GameObject go=CreateBox(parent,name,position,size,material);
        if(!solid){go.GetComponent<Collider>().enabled=false;nonSolidDecor.Add(go);}
        return go;
    }
    private void GrayText(Transform parent,string value,Vector3 at,float size,float yaw=0)
    {
        GameObject go=new GameObject("Borough_Lettering");go.transform.SetParent(parent,false);go.transform.localPosition=at;go.transform.localRotation=Quaternion.Euler(0,yaw,0);
        TextMesh text=go.AddComponent<TextMesh>();text.text=value;text.fontSize=64;text.characterSize=size*.12f;text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;text.color=new Color(.93f,.93f,.93f);
        DepthTestWorldText(text);
    }
    private static readonly Dictionary<Texture,Material> worldTextMaterials=new Dictionary<Texture,Material>();
    /// <summary>
    /// The default TextMesh font material uses ZTest Always, so signs draw through walls. UI/Default is always included in
    /// player builds (unlike Unlit/Transparent Cutout), so it is used with its depth test forced to LessEqual.
    /// </summary>
    private static void DepthTestWorldText(TextMesh text)
    {
        Renderer renderer=text.GetComponent<Renderer>();
        // (TextMesh.font is stripped from player builds; the renderer already holds the font material.)
        Texture fontTexture=renderer!=null&&renderer.sharedMaterial!=null?renderer.sharedMaterial.mainTexture:null;
        if(fontTexture==null)return;
        if(!worldTextMaterials.TryGetValue(fontTexture,out Material ink)||ink==null)
        {
            Shader ui=Shader.Find("UI/Default");
            if(ui==null)return;
            ink=new Material(ui){name="WorldText_DepthTested",mainTexture=fontTexture};
            ink.SetColor("_TextureSampleAdd",new Color(1,1,1,0));   // alpha-only font atlas -> white glyphs tinted by the vertex color
            ink.SetFloat("unity_GUIZTestMode",(float)UnityEngine.Rendering.CompareFunction.LessEqual);
            ink.EnableKeyword("UNITY_UI_ALPHACLIP");
            worldTextMaterials[fontTexture]=ink;
        }
        renderer.sharedMaterial=ink;
    }
    private void GrayLamp(Transform parent,Vector3 at)
    {
        GrayBox(parent,"Borough_LampBase",at+Vector3.up*.2f,new Vector3(.7f,.4f,.7f),boroughMetal);
        GrayBox(parent,"Borough_LampPost",at+Vector3.up*3,new Vector3(.18f,6,.18f),boroughMetal);
        GrayBox(parent,"Borough_LampArm",at+new Vector3(.7f,6,0),new Vector3(1.6f,.18f,.18f),boroughMetal);
        GrayBox(parent,"Borough_LanternFrame",at+new Vector3(1.4f,5.75f,0),new Vector3(.65f,.75f,.65f),boroughDark,false);
        GrayBox(parent,"Borough_LanternGlass",at+new Vector3(1.4f,5.73f,-.34f),new Vector3(.4f,.5f,.03f),boroughWhite,false);
    }
    private void GrayBench(Transform parent,Vector3 at,float yaw)
    {
        Transform bench=new GameObject("Borough_Bench").transform;bench.SetParent(parent,false);bench.localPosition=at;bench.localRotation=Quaternion.Euler(0,yaw,0);
        GrayBox(bench,"BenchSeat",new Vector3(0,.55f,0),new Vector3(3,.2f,.8f),boroughMetal);
        GrayBox(bench,"BenchBack",new Vector3(0,1,-.35f),new Vector3(3,.8f,.15f),boroughDark);
        foreach(float x in new[]{-1f,1f})GrayBox(bench,"BenchLeg",new Vector3(x,.25f,0),new Vector3(.15f,.5f,.65f),boroughMetal);
    }
    private void GraySedan(Transform parent,Vector3 at,float yaw)
    {
        Transform car=new GameObject("Borough_VintageSedan").transform;car.SetParent(parent,false);car.localPosition=at;car.localRotation=Quaternion.Euler(0,yaw,0);
        GrayBox(car,"SedanBody",new Vector3(0,.65f,0),new Vector3(2.1f,.9f,5.4f),boroughDark);
        GrayBox(car,"SedanCabin",new Vector3(0,1.45f,-.3f),new Vector3(1.8f,1.15f,2.5f),boroughMetal);
        GrayBox(car,"SedanWindscreen",new Vector3(0,1.48f,.97f),new Vector3(1.55f,.65f,.05f),boroughLight,false);
        GrayBox(car,"SedanGrille",new Vector3(0,.7f,2.73f),new Vector3(.9f,.65f,.05f),boroughLight,false);
        foreach(float x in new[]{-.8f,.8f})GrayBox(car,"SedanHeadlight",new Vector3(x,.85f,2.74f),new Vector3(.3f,.3f,.05f),boroughWhite,false);
        foreach(float x in new[]{-1.05f,1.05f})foreach(float z in new[]{-1.75f,1.75f})
        {
            GameObject wheel=GameObject.CreatePrimitive(PrimitiveType.Cylinder);wheel.name="Borough_SedanWheel";wheel.transform.SetParent(car,false);
            wheel.transform.localPosition=new Vector3(x,.45f,z);wheel.transform.localRotation=Quaternion.Euler(0,0,90);wheel.transform.localScale=new Vector3(.9f,.15f,.9f);wheel.GetComponent<Renderer>().sharedMaterial=boroughRoad;
        }
    }
    private void PaintBoroughMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float dx=(Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1))-BoroughCenter.x)*mapScale/BoroughScale;
            float dz=(Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1))-BoroughCenter.y)*mapScale/BoroughScale;
            if(Mathf.Abs(dx)>122||Mathf.Abs(dz)>114)continue;
            bool road=Mathf.Abs(dx)<6||Mathf.Abs(Mathf.Abs(dx)-62)<6||Mathf.Abs(dz)<6||Mathf.Abs(Mathf.Abs(dz)-58)<6;
            float gray=road?.16f:.51f;pixels[y*width+x]=new Color(gray,gray,gray);
        }
    }
}
