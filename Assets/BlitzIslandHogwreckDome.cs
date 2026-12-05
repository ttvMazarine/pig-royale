using UnityEngine;
using System.Collections.Generic;

// Stage 3: one derby stadium. All stadium geometry uses metres at the original prop scale.
public partial class BlitzIslandGenerator
{
    private static readonly Vector2 HogwreckCenter = new Vector2(320f, -300f);
    private const float HogwreckGround = 12f;
    private Material hogConcrete, hogDirt, hogAsphalt, hogSteel, hogOrange, hogCream, hogRubber, hogGlass;
    private float HogScale => propScale / 0.45f;

    private float ApplyHogwreckTerrain(float x, float z, float original)
    {
        float dx = (x-HogwreckCenter.x)*mapScale/HogScale;
        float dz = (z-HogwreckCenter.y)*mapScale/HogScale;
        // Flatten the arena and workshops, with a generous walkable transition to existing terrain.
        float distance = Mathf.Sqrt(dx*dx/(119f*119f)+dz*dz/(112f*112f));
        float blend = 1f-Mathf.SmoothStep(0f,1f,Mathf.Clamp01((distance-1f)/0.22f));
        return Mathf.Lerp(original,HogwreckGround,blend);
    }

    private void BuildHogwreckDome()
    {
        hogConcrete=CreateMat(new Color(0.43f,0.46f,0.49f),0.12f);
        hogDirt=CreateMat(new Color(0.48f,0.25f,0.11f),0.08f);
        hogAsphalt=CreateMat(new Color(0.105f,0.12f,0.14f),0.1f);
        hogSteel=CreateMat(new Color(0.16f,0.21f,0.26f),0.4f);
        hogOrange=CreateMat(new Color(0.96f,0.30f,0.055f),0.25f);
        hogCream=CreateMat(new Color(0.94f,0.87f,0.65f),0.12f);
        hogRubber=CreateMat(new Color(0.045f,0.05f,0.06f),0.08f);
        hogGlass=CreateMat(new Color(0.16f,0.38f,0.46f),0.45f);
        ApplyProceduralTexture(hogDirt,MakeFortniteTexture("HogwreckDirt",new Color(.45f,.24f,.12f),new Color(.59f,.34f,.17f),0),new Vector2(32,32));
        Transform root=new GameObject("HogwreckDome").transform;
        root.SetParent(mapRoot,false);
        root.localPosition=new Vector3(HogwreckCenter.x*mapScale,HogwreckGround*propScale,HogwreckCenter.y*mapScale);
        root.localScale=Vector3.one*HogScale;

        HogRing(root,"Hogwreck_Foundation",0,1,84,64,0.06f,0.06f,hogConcrete,true);
        HogRing(root,"Hogwreck_DerbyFloor",0,1,60,44,0.09f,0.09f,hogDirt,true);
        HogRing(root,"Hogwreck_RacingLoop",0.81f,1,75,56,0.10f,0.10f,hogAsphalt,true);
        // Ring markings follow the same oval and remain free of obstacles for Hot Rod's ram.
        HogRing(root,"Hogwreck_TrackOuterLine",0.985f,1,75,56,0.12f,0.12f,hogCream,false);
        HogRing(root,"Hogwreck_TrackInnerLine",0.81f,0.825f,75,56,0.12f,0.12f,hogOrange,false);
        for(int i=0;i<10;i++) for(int row=0;row<2;row++)
            HogBox(root,"Hogwreck_FinishChecker",new Vector3(-5+i,0.14f,-50f+row),new Vector3(1,.035f,1),(i+row)%2==0?hogCream:hogRubber,false);

        const int segments=48;
        for(int i=0;i<segments;i++)
        {
            float a=(i+.5f)*Mathf.PI*2/segments;
            // Four gates centered on the cardinal axes, clear from arena floor to the exterior.
            bool gate=Mathf.Abs(Mathf.Sin(2*a))<.30f;
            Vector3 at=new Vector3(Mathf.Cos(a)*82,4,Mathf.Sin(a)*62);
            Vector3 tangent=new Vector3(-82*Mathf.Sin(a),0,62*Mathf.Cos(a));
            if(!gate)
            {
                GameObject wall=HogBox(root,"Hogwreck_OuterWall",at,new Vector3(1.1f,8,tangent.magnitude*Mathf.PI*2/segments+0.12f),hogConcrete);
                wall.transform.localRotation=Quaternion.LookRotation(tangent);
                GameObject band=HogBox(root,"Hogwreck_OrangeBand",at+Vector3.up*3,new Vector3(1.3f,1.3f,tangent.magnitude*Mathf.PI*2/segments+.12f),hogOrange,false);
                band.transform.localRotation=Quaternion.LookRotation(tangent);
            }
        }
        // Roof panels curve up to an open oculus. The hollow centre is genuinely open for drops.
        float[] radii={1f,.80f,.60f,.38f}; float[] heights={16f,28f,35f,38f};
        for(int sector=0;sector<32;sector++)
            for(int band=0;band<3;band++)
                HogRoofPanel(root,sector,32,radii[band],radii[band+1],heights[band],heights[band+1],sector%4==0?hogOrange:hogSteel);
        for(int i=0;i<16;i++)
        {
            float a=(i+.5f)*Mathf.PI*2/16;
            Vector3 foot=new Vector3(Mathf.Cos(a)*83,0,Mathf.Sin(a)*63);
            HogBox(root,"Hogwreck_SupportColumn",foot+Vector3.up*8,new Vector3(.8f,16,.8f),hogSteel);
            for(int b=0;b<3;b++)
                HogBeam(root,new Vector3(Mathf.Cos(a)*85*radii[b],heights[b]-.35f,Mathf.Sin(a)*65*radii[b]),
                    new Vector3(Mathf.Cos(a)*85*radii[b+1],heights[b+1]-.35f,Mathf.Sin(a)*65*radii[b+1]),.55f,hogCream);
        }
        // Walk-up stands use 0.35 m steps, below the character controller's step height.
        for(int section=0;section<4;section++) HogStand(root,section*90f+15f,section*90f+75f);

        HogRamp(root,new Vector3(-20,.1f,0),90,12,17,4.5f);
        HogRamp(root,new Vector3(20,.1f,0),-90,12,17,4.5f);
        HogRamp(root,new Vector3(0,.1f,-27),0,9,13,2.6f);
        HogRamp(root,new Vector3(0,.1f,27),180,9,13,2.6f);
        // Wrecks and tyres break sight lines in the dirt bowl without obstructing the oval or gates.
        Vector3[] wrecks={new Vector3(-38,0,-17),new Vector3(-30,0,21),new Vector3(35,0,20),new Vector3(38,0,-18),
            new Vector3(-12,0,-15),new Vector3(13,0,15),new Vector3(-43,0,8),new Vector3(43,0,-5),
            new Vector3(-8,0,34),new Vector3(9,0,-34)};
        for(int i=0;i<wrecks.Length;i++) HogWreck(root,wrecks[i],i*53f,i%2==0?hogOrange:hogGlass);
        foreach(Vector3 p in new[]{new Vector3(-33,0,-30),new Vector3(33,0,30),new Vector3(-34,0,30),new Vector3(34,0,-30)})
            for(int i=-1;i<=1;i++) HogTyres(root,p+Vector3.right*i*1.5f);

        // Gate lintels stay above player and vehicle height. Four unobstructed approaches remain at ground level.
        for(int i=0;i<4;i++)
        {
            float a=i*Mathf.PI*.5f;
            Transform gate=new GameObject("Hogwreck_Gate_"+i).transform;gate.SetParent(root,false);
            gate.localPosition=new Vector3(Mathf.Cos(a)*82,0,Mathf.Sin(a)*62);
            gate.localRotation=Quaternion.Euler(0,-90-i*90,0);
            HogBox(gate,"GateHeader",new Vector3(0,9,0),new Vector3(17,2,2),hogOrange);
            HogText(gate,"GATE "+(i+1),new Vector3(0,9,-1.05f),1.2f,hogCream.color);
        }
        // Pig face above the main entrance: roof ears, a projecting snout and two dark nostrils.
        HogBox(root,"Hogwreck_PigSign",new Vector3(0,17,-64),new Vector3(32,9,1.4f),hogOrange);
        HogEar(root,new Vector3(-12,21,-64));HogEar(root,new Vector3(12,21,-64));
        HogBox(root,"Hogwreck_Snout",new Vector3(0,16,-65.4f),new Vector3(11,4.8f,1.8f),hogCream);
        HogBox(root,"Hogwreck_Nostril",new Vector3(-2.6f,16,-66.35f),new Vector3(1.4f,2,.1f),hogRubber,false);
        HogBox(root,"Hogwreck_Nostril",new Vector3(2.6f,16,-66.35f),new Vector3(1.4f,2,.1f),hogRubber,false);
        foreach(float x in new[]{-9f,9f})HogBox(root,"Hogwreck_Eye",new Vector3(x,19,-64.8f),new Vector3(2,1.2f,.1f),hogRubber,false);
        HogText(root,"HOGWRECK DOME",new Vector3(0,11.7f,-65.3f),1.65f,hogCream.color);
        HogBox(root,"Hogwreck_Scoreboard",new Vector3(0,12,61),new Vector3(24,8,1),hogSteel);
        HogText(root,"SMASH. SKID. SURVIVE.",new Vector3(0,12,60.4f),1.05f,hogCream.color);

        // Pit workshops use the existing enterable-building and bot-route system.
        for(int side=-1;side<=1;side+=2)
        {
            Vector2 p=HogwreckCenter+new Vector2(side*34,-87)*HogScale/mapScale;
            CreateFortniteHouse(p,new Vector2(23,20),8,0,hogConcrete,hogOrange,"Hogwreck_PitWorkshop_"+side,
                hasPorch:false,hasChimney:false,stories:1,maxChests:2,roofAccess:true,roofChest:true,openPlan:true);
            Transform awning=new GameObject("Hogwreck_PitCanopy").transform;awning.SetParent(root,false);
            awning.localPosition=new Vector3(side*34,0,-72);
            HogBox(awning,"CanopyRoof",new Vector3(0,5,0),new Vector3(22,.35f,10),hogSteel);
            foreach(float x in new[]{-10f,10f})HogBox(awning,"CanopyPost",new Vector3(x,2.5f,3.5f),new Vector3(.45f,5,.45f),hogOrange);
            HogWreck(awning,new Vector3(0,0,0),90,hogOrange);
            HogText(awning,side<0?"PIT 01":"PIT 02",new Vector3(0,4,-5.2f),1f,hogCream.color);
        }
        foreach(Vector3 p in new[]{new Vector3(-43,.2f,-23),new Vector3(43,.2f,23),new Vector3(0,.2f,36),new Vector3(0,.2f,-36)})
        { CreateLootChest(root,p);poiOutdoorChestCount++; }
        BuildHogwreckFightingRoutes(root);
        Debug.Log("[HogwreckDome] Open driving bowl and oval, covered pit lanes, four gates and a raised spectator circuit with four ramps.");
    }

    private GameObject HogBox(Transform parent,string label,Vector3 p,Vector3 size,Material mat,bool solid=true)
    {
        GameObject box=CreateBox(parent,label,p,size,mat);
        if(!solid){box.GetComponent<Collider>().enabled=false;nonSolidDecor.Add(box);}
        return box;
    }
    private void HogText(Transform parent,string text,Vector3 p,float size,Color color)
    {
        GameObject go=new GameObject("Hogwreck_SignText");go.transform.SetParent(parent,false);go.transform.localPosition=p;
        TextMesh label=go.AddComponent<TextMesh>();label.text=text;label.fontSize=64;label.characterSize=size*.12f;
        label.anchor=TextAnchor.MiddleCenter;label.alignment=TextAlignment.Center;label.color=color;
        DepthTestWorldText(label);
    }
    private void HogMesh(Transform parent,string label,List<Vector3> vertices,List<int> triangles,Material material,bool solid)
    {
        Mesh mesh=new Mesh();mesh.name=label;mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        GameObject go=new GameObject(label);go.transform.SetParent(parent,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial=material;
        if(solid)go.AddComponent<MeshCollider>().sharedMesh=mesh;
    }
    private void HogRing(Transform parent,string label,float inner,float outer,float rx,float rz,float innerY,float outerY,Material material,bool solid)
    {
        var v=new List<Vector3>();var t=new List<int>();
        for(int i=0;i<96;i++)
        {
            float a=i*Mathf.PI*2/96,b=(i+1)*Mathf.PI*2/96;int n=v.Count;
            v.Add(new Vector3(Mathf.Cos(a)*rx*outer,outerY,Mathf.Sin(a)*rz*outer));
            v.Add(new Vector3(Mathf.Cos(b)*rx*outer,outerY,Mathf.Sin(b)*rz*outer));
            v.Add(new Vector3(Mathf.Cos(b)*rx*inner,innerY,Mathf.Sin(b)*rz*inner));
            v.Add(new Vector3(Mathf.Cos(a)*rx*inner,innerY,Mathf.Sin(a)*rz*inner));
            t.AddRange(new[]{n,n+2,n+1,n,n+3,n+2});
        }
        HogMesh(parent,label,v,t,material,solid);
    }
    private void HogRoofPanel(Transform parent,int sector,int count,float outer,float inner,float outerY,float innerY,Material mat)
    {
        float a=sector*Mathf.PI*2/count,b=(sector+1)*Mathf.PI*2/count;
        var v=new List<Vector3>{new Vector3(Mathf.Cos(a)*85*outer,outerY,Mathf.Sin(a)*65*outer),new Vector3(Mathf.Cos(b)*85*outer,outerY,Mathf.Sin(b)*65*outer),
            new Vector3(Mathf.Cos(b)*85*inner,innerY,Mathf.Sin(b)*65*inner),new Vector3(Mathf.Cos(a)*85*inner,innerY,Mathf.Sin(a)*65*inner)};
        // Separate back-face vertices keep their normals from cancelling the outside normals.
        v.AddRange(v.ToArray());
        HogMesh(parent,"Hogwreck_RoofPanel",v,new List<int>{0,2,1,0,3,2,4,5,6,4,6,7},mat,true);
    }
    private void HogBeam(Transform parent,Vector3 a,Vector3 b,float width,Material mat)
    {
        GameObject beam=HogBox(parent,"Hogwreck_RoofRib",(a+b)*.5f,new Vector3(width,width,Vector3.Distance(a,b)),mat);
        beam.transform.localRotation=Quaternion.LookRotation(b-a);
    }
    private void HogStand(Transform parent,float startAngle,float endAngle)
    {
        Transform stand=new GameObject("Hogwreck_Grandstand").transform;stand.SetParent(parent,false);
        // Curved tiers stay outside the oval track, with gaps at every entrance.
        for(int tier=0;tier<6;tier++)
        {
            float inner=1.015f+tier*.012f,outer=inner+.012f,h=(tier+1)*.35f;
            var v=new List<Vector3>();var t=new List<int>();
            for(int segment=0;segment<12;segment++)
            {
                float a=Mathf.Lerp(startAngle,endAngle,segment/12f)*Mathf.Deg2Rad;
                float b=Mathf.Lerp(startAngle,endAngle,(segment+1)/12f)*Mathf.Deg2Rad;int n=v.Count;
                Vector3 ia=new Vector3(Mathf.Cos(a)*75*inner,0,Mathf.Sin(a)*56*inner);
                Vector3 ib=new Vector3(Mathf.Cos(b)*75*inner,0,Mathf.Sin(b)*56*inner);
                Vector3 oa=new Vector3(Mathf.Cos(a)*75*outer,0,Mathf.Sin(a)*56*outer);
                Vector3 ob=new Vector3(Mathf.Cos(b)*75*outer,0,Mathf.Sin(b)*56*outer);
                v.AddRange(new[]{ia,ib,oa,ob,ia+Vector3.up*h,ib+Vector3.up*h,oa+Vector3.up*h,ob+Vector3.up*h});
                int[] faces={4,5,6,5,7,6,0,4,2,4,6,2,1,3,5,3,7,5,0,1,4,1,5,4,2,6,3,3,6,7,0,2,1,1,2,3};
                foreach(int f in faces)t.Add(n+f);
            }
            HogMesh(stand,"Hogwreck_SeatTier",v,t,tier%2==0?hogOrange:hogCream,true);
        }
        float angle=(startAngle+endAngle)*.5f*Mathf.Deg2Rad;
        CreateLootChest(stand,new Vector3(Mathf.Cos(angle)*75*1.081f,2.15f,Mathf.Sin(angle)*56*1.081f));poiOutdoorChestCount++;
    }
    private void HogRamp(Transform parent,Vector3 at,float yaw,float width,float length,float height)
    {
        Transform ramp=new GameObject("Hogwreck_StuntRamp").transform;ramp.SetParent(parent,false);ramp.localPosition=at;ramp.localRotation=Quaternion.Euler(0,yaw,0);
        float w=width*.5f,l=length*.5f;
        var v=new List<Vector3>{new Vector3(-w,0,-l),new Vector3(w,0,-l),new Vector3(-w,0,l),new Vector3(w,0,l),new Vector3(-w,height,l),new Vector3(w,height,l)};
        HogMesh(ramp,"Hogwreck_RampWedge",v,new List<int>{0,4,1,1,4,5,0,2,4,1,5,3,2,3,5,2,5,4,0,1,2,1,3,2},hogOrange,true);
        for(int i=-1;i<=1;i+=2)
        {
            Vector3 a=new Vector3(i*(w-.35f),.03f,-l),b=new Vector3(i*(w-.35f),height+.03f,l);
            GameObject stripe=HogBox(ramp,"Hogwreck_RampStripe",(a+b)*.5f,new Vector3(.45f,.04f,Vector3.Distance(a,b)),hogCream,false);
            stripe.transform.localRotation=Quaternion.LookRotation(b-a);
        }
    }
    private void HogWreck(Transform parent,Vector3 at,float yaw,Material paint)
    {
        Transform car=new GameObject("Hogwreck_CarWreck").transform;car.SetParent(parent,false);car.localPosition=at+Vector3.up*.12f;car.localRotation=Quaternion.Euler(0,yaw,0);
        HogBox(car,"WreckBody",new Vector3(0,.7f,0),new Vector3(2.4f,1,5.2f),paint);
        GameObject cab=HogBox(car,"CrushedCab",new Vector3(.15f,1.5f,-.2f),new Vector3(2,1.1f,2.2f),hogGlass);cab.transform.localRotation=Quaternion.Euler(0,0,8);
        HogBox(car,"WreckBumper",new Vector3(0,.5f,2.65f),new Vector3(2.6f,.35f,.2f),hogSteel);
        foreach(float x in new[]{-1.2f,1.2f})foreach(float z in new[]{-1.7f,1.7f})
        {
            GameObject tyre=GameObject.CreatePrimitive(PrimitiveType.Cylinder);tyre.name="WreckTyre";tyre.transform.SetParent(car,false);
            tyre.transform.localPosition=new Vector3(x,.5f,z);tyre.transform.localRotation=Quaternion.Euler(0,0,90);tyre.transform.localScale=new Vector3(.95f,.2f,.95f);
            tyre.GetComponent<Renderer>().sharedMaterial=hogRubber;
        }
    }
    private void HogTyres(Transform parent,Vector3 at)
    {
        for(int j=0;j<3;j++)
        {
            GameObject tyre=GameObject.CreatePrimitive(PrimitiveType.Cylinder);tyre.name="Hogwreck_TyreStack";tyre.transform.SetParent(parent,false);
            tyre.transform.localPosition=at+Vector3.up*(.25f+j*.5f);tyre.transform.localScale=new Vector3(1.35f,.25f,1.35f);tyre.GetComponent<Renderer>().sharedMaterial=hogRubber;
        }
    }
    private void HogEar(Transform parent,Vector3 at)
    {
        var v=new List<Vector3>{at+new Vector3(-4,0,0),at+new Vector3(4,0,0),at+new Vector3(0,8,0)};
        v.AddRange(v.ToArray());
        HogMesh(parent,"Hogwreck_PigEar",v,new List<int>{0,1,2,3,5,4},hogOrange,false);
    }
    private void PaintHogwreckMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++) for(int x=0;x<width;x++)
        {
            float dx=(Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1))-HogwreckCenter.x)*mapScale/HogScale;
            float dz=(Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1))-HogwreckCenter.y)*mapScale/HogScale;
            float r=Mathf.Sqrt(dx*dx/(85*85)+dz*dz/(65*65));
            if(r>1)continue;
            float angle=Mathf.Atan2(dz/65,dx/85)+Mathf.PI;
            pixels[y*width+x]=r>.38f?((Mathf.FloorToInt(angle/(Mathf.PI*2)*32)%4==0)?new Color(.94f,.3f,.06f):new Color(.20f,.26f,.31f)):new Color(.52f,.3f,.14f);
        }
    }
}
