using UnityEngine;
using System.Collections.Generic;

public partial class BlitzIslandGenerator
{
    public const float UndertideFloorY=-45f;
    public const float UndertideRadius=110f;
    public Vector3 UndertideWorldCenter => new Vector3(lakeCenter.x*mapScale,UndertideFloorY,lakeCenter.y*mapScale);
    public bool IsInsideUndertide(Vector3 p) => Vector2.Distance(new Vector2(p.x,p.z),new Vector2(UndertideWorldCenter.x,UndertideWorldCenter.z))<130f && p.y>UndertideFloorY-9f;
    public bool TryUndertideLift(Vector3 p,out Vector3 velocity)
    {
        Vector3 d=p-UndertideWorldCenter;d.y=0;float r=d.magnitude;
        velocity=Vector3.zero;
        if(r<108.5f||r>122f||p.y<UndertideFloorY-2)return false;
        // The curtain is centred on r=111 (inner face 109.75). Only fighters inside the falling water ride it:
        // the basin floor beside it and the shoreline collar on top (r>=110, over the outer half of the water) are ground.
        Vector3 rimPoint=UndertideWorldCenter+d.normalized*111f;
        float riverDistance=riverGrid.Distance(new Vector2(rimPoint.x/mapScale,rimPoint.z/mapScale),out _)/K;
        float crest=UndertideFloorY+(riverDistance<7f?45.06f:51f);
        if(p.y<crest-.5f){velocity=Vector3.up*18f;return true;}                       // rising inside the curtain
        if(r<=111.5f&&p.y<crest+3f){velocity=Vector3.up*18f+d.normalized*35f;return true;} // topping out onto the shore
        return false;
    }
    /// <summary>
    /// Height of the shoreline collar (same formula as its vertices in BuildUndertideShore). The coarse terrain under the
    /// collar is removed, so GetWorldHeight there is a buried slope; the fighter floor-safety snap uses this instead.
    /// </summary>
    public bool TryGetUndertideShoreHeight(float worldX,float worldZ,out float height)
    {
        height=0f;
        Vector3 c=UndertideWorldCenter;
        float r=Vector2.Distance(new Vector2(worldX,worldZ),new Vector2(c.x,c.z));
        if(r<110f||r>150f)return false;
        float original=GetWorldHeight(worldX,worldZ);
        float d=riverGrid.Distance(new Vector2(worldX/mapScale,worldZ/mapScale),out _)/K;
        float rim=CarveRiverChannel(6f/propScale,d)*propScale;
        float blend=Mathf.SmoothStep(0,1,Mathf.Clamp01((r-122f)/28f));
        height=Mathf.Lerp(rim,original,blend)+.035f;
        if(d>RIVER_HALF_WIDTH+RIVER_BANK_WIDTH)height=Mathf.Max(height,original+.035f);
        return true;
    }
    private float ApplyUndertideTerrain(float x,float z,float original)
    {
        float r=Vector2.Distance(new Vector2(x,z),lakeCenter)*mapScale;
        if(r>124)return original;
        float t=Mathf.SmoothStep(0,1,Mathf.Clamp01((r-110)/14));
        float rim=CarveRiverChannel(Mathf.Max(original,12f),riverGrid.Distance(new Vector2(x,z),out _)/K);
        return Mathf.Lerp(UndertideFloorY/propScale,rim,t);
    }
    private void BuildUndertideShore(Transform root)
    {
        // A continuous, solid polar mesh meets the curtain exactly, hiding the coarse terrain's sawtooth rim.
        const int segments=512,rows=24;
        var verts=new List<Vector3>();var tris=new List<int>();var uv=new List<Vector2>();
        var streamVerts=new List<Vector3>();var streamTris=new List<int>();var streamUV=new List<Vector2>();
        for(int row=0;row<=rows;row++)for(int i=0;i<=segments;i++)
        {
            float r=Mathf.Lerp(110f,150f,(float)row/rows),a=(float)i/segments*Mathf.PI*2;
            Vector3 p=UndertideWorldCenter+new Vector3(Mathf.Cos(a)*r,0,Mathf.Sin(a)*r);
            float original=GetWorldHeight(p.x,p.z);
            float d=riverGrid.Distance(new Vector2(p.x/mapScale,p.z/mapScale),out _)/K;
            float rim=CarveRiverChannel(6f/propScale,d)*propScale;
            float blend=Mathf.SmoothStep(0,1,Mathf.Clamp01((r-122f)/28f));
            p.y=Mathf.Lerp(rim,original,blend)+.035f;
            // Beyond the narrow river channels, never leave buried terrain poking through the collar.
            if(d>RIVER_HALF_WIDTH+RIVER_BANK_WIDTH)p.y=Mathf.Max(p.y,original+.035f);
            verts.Add(root.InverseTransformPoint(p));uv.Add(new Vector2(p.x,p.z)*.08f);
        }
        for(int row=0;row<rows;row++)for(int i=0;i<segments;i++)
        {
            int k=row*(segments+1)+i;tris.AddRange(new[]{k,k+1,k+segments+1,k+1,k+segments+2,k+segments+1});
            Vector3 midpoint=root.TransformPoint((verts[k]+verts[k+segments+2])*.5f);
            float d=riverGrid.Distance(new Vector2(midpoint.x/mapScale,midpoint.z/mapScale),out _)/K;
            if(d<RIVER_HALF_WIDTH+RIVER_BANK_WIDTH*.4f && (verts[k].y+verts[k+segments+2].y)*.5f<45.05f)
            {
                int j=streamVerts.Count;
                foreach(int index in new[]{k,k+1,k+segments+1,k+segments+2})
                {Vector3 v=verts[index];v.y=45.06f;streamVerts.Add(v);streamUV.Add(new Vector2(v.x,v.z)*.08f);}
                streamTris.AddRange(new[]{j,j+1,j+2,j+1,j+3,j+2});
            }
        }
        void Surface(string name,List<Vector3> v,List<int> t,List<Vector2> tex,Material material,bool solid)
        {
            var mesh=new Mesh();mesh.name=name;mesh.SetVertices(v);mesh.SetUVs(0,tex);mesh.SetTriangles(t,0);mesh.RecalculateNormals();
            var go=new GameObject(name);go.transform.SetParent(root,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
            if(solid)go.AddComponent<MeshCollider>().sharedMesh=mesh;
        }
        Surface("Undertide_ContinuousShore",verts,tris,uv,grassMat,true);
        Surface("Undertide_RiverConnections",streamVerts,streamTris,streamUV,waterMat,false);
    }
    private bool IsUndertideFloor(float x,float z) => Vector2.Distance(new Vector2(x,z),lakeCenter)*mapScale<111f;
    private Mesh UndertideOceanMesh(float extent)
    {
        // Retain the coarse open-ocean grid; refine only cells surrounding the dry city's opening.
        var v=new List<Vector3>();var uv=new List<Vector2>();var tris=new List<int>();
        Vector3 c=UndertideWorldCenter;float size=extent*2/64;
        for(int z=0;z<64;z++)for(int x=0;x<64;x++)
        {
            float x0=-extent+x*size,z0=-extent+z*size;
            float dx=Mathf.Max(x0-c.x,0,c.x-x0-size),dz=Mathf.Max(z0-c.z,0,c.z-z0-size);
            int steps=dx*dx+dz*dz<170*170?16:1;
            for(int j=0;j<steps;j++)for(int i=0;i<steps;i++)
            {
                float a=x0+i*size/steps,b=z0+j*size/steps,s=size/steps;
                float nearX=Mathf.Clamp(c.x,a,a+s),nearZ=Mathf.Clamp(c.z,b,b+s);
                if((nearX-c.x)*(nearX-c.x)+(nearZ-c.z)*(nearZ-c.z)<124*124)continue;
                int k=v.Count;v.AddRange(new[]{new Vector3(a,0,b),new Vector3(a+s,0,b),new Vector3(a,0,b+s),new Vector3(a+s,0,b+s)});
                for(int n=0;n<4;n++)uv.Add(new Vector2((v[k+n].x+extent)/(extent*2),(v[k+n].z+extent)/(extent*2)));
                tris.AddRange(new[]{k,k+2,k+1,k+1,k+2,k+3});
            }
        }
        var mesh=new Mesh();mesh.name="OceanWithUndertideOpening";mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(v);mesh.SetUVs(0,uv);mesh.SetTriangles(tris,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }
    private void BuildUndertideCity()
    {
        Material coral=CreateMat(new Color(.84f,.34f,.35f)),peach=CreateMat(new Color(.96f,.65f,.45f));
        Material pearl=CreateMat(new Color(.86f,.89f,.78f)),teal=CreateMat(new Color(.09f,.42f,.46f));
        Material sand=CreateMat(new Color(.62f,.69f,.58f)),water=CreateMat(new Color(.07f,.58f,.76f),.8f);
        ApplyProceduralTexture(water,MakeFortniteTexture("Undertide_FlowingWater",new Color(.06f,.45f,.72f),new Color(.40f,.85f,.96f),6),new Vector2(1.5f,8f));
        Transform root=new GameObject("UndertideCity").transform;root.SetParent(mapRoot,false);root.localPosition=UndertideWorldCenter;
        root.gameObject.AddComponent<UndertideWaterFlow>().water=water;
        BuildUndertideShore(root);
        // Terraced water curtains enclose a completely dry playable bowl, with visible rising streams.
        for(int i=0;i<128;i++)
        {
            float a=(i+.5f)*Mathf.PI*2/128;Vector3 radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            Vector3 rimPoint=UndertideWorldCenter+radial*111f;
            float riverDistance=riverGrid.Distance(new Vector2(rimPoint.x/mapScale,rimPoint.z/mapScale),out _)/K;
            // At river mouths the curtain crest meets sea-level water instead of forming a six-metre dam.
            float curtainHeight=riverDistance<7f?45.06f:51f;
            GameObject wall=GrayBox(root,"Undertide_WaterWall",radial*111f+Vector3.up*(curtainHeight*.5f),new Vector3(5.6f,curtainHeight,2.5f),water,false);
            wall.transform.localRotation=Quaternion.LookRotation(radial);
            if(i%4==0)
            {
                var stripe=GrayBox(root,"Undertide_UpcurrentFoam",radial*109.5f+Vector3.up*25.5f,new Vector3(.4f,50f,.12f),pearl,false);
                stripe.transform.localRotation=Quaternion.LookRotation(radial);
            }
            var rim=GrayBox(root,"Undertide_FoamingRim",radial*111f+Vector3.up*curtainHeight,new Vector3(5.7f,.6f,3),pearl,false);rim.transform.localRotation=Quaternion.LookRotation(radial);
            // The curtain itself is not solid and the terrain under the shore collar is cut away. The collar now reaches into
            // the curtain (r=110), so this invisible backstop sits right under its inner edge: riders stay on the inner side
            // of the water (never under the collar) and top out over it onto the shore.
            // Ignore Raycast layer: blocks CharacterControllers only, never shots, pings or ground checks.
            const float backstopBelow=8f;
            var backstop=new GameObject("Undertide_WallBackstop");backstop.layer=2;backstop.transform.SetParent(root,false);
            backstop.transform.localPosition=radial*110.3f+Vector3.up*((curtainHeight-backstopBelow)*.5f);
            backstop.transform.localRotation=Quaternion.LookRotation(radial);
            backstop.AddComponent<BoxCollider>().size=new Vector3(2*Mathf.PI*110.3f/128f*1.15f,curtainHeight+backstopBelow,.6f);
        }
        // Cross-canals are shallow decorative waterways with a solid bed and four bridge crossings.
        foreach(bool alongX in new[]{false,true})
        {
            GrayBox(root,"Undertide_CanalBed",new Vector3(0,.035f,0),alongX?new Vector3(184,.07f,6):new Vector3(6,.07f,184),teal);
            GrayBox(root,"Undertide_CanalWater",new Vector3(0,.09f,0),alongX?new Vector3(184,.02f,5.5f):new Vector3(5.5f,.02f,184),water,false);
            foreach(float at in new[]{-58f,58f})
            {
                Vector3 pos=alongX?new Vector3(at,.16f,0):new Vector3(0,.16f,at);
                GrayBox(root,"Undertide_Bridge",pos,alongX?new Vector3(8,.22f,10):new Vector3(10,.22f,8),pearl);
                foreach(float side in new[]{-1f,1f})foreach(float end in new[]{-3.5f,3.5f})
                    GrayBox(root,"Undertide_BridgeRail",pos+(alongX?new Vector3(side*4,1,end):new Vector3(end,1,side*4)),alongX?new Vector3(.25f,1.5f,3):new Vector3(3,1.5f,.25f),teal);
            }
        }
        GrayBox(root,"Undertide_PalacePlaza",new Vector3(0,.08f,0),new Vector3(36,.16f,36),pearl);
        Vector2[] blocks={new Vector2(-45,-40),new Vector2(45,-40),new Vector2(-45,40),new Vector2(45,40),new Vector2(-72,0),new Vector2(72,0)};
        for(int i=0;i<blocks.Length;i++)
        {
            if(i>=2)
            {
                BuildCoralPavilion(root,blocks[i],i,coral,pearl,teal);
                continue;
            }
            Vector2 p=lakeCenter+blocks[i]/mapScale;
            CreateFortniteHouse(p,new Vector2(24,24),8,i%2==0?90:270,i%2==0?coral:peach,teal,"Undertide_CoralHouse_"+i,false,false,stories:i<4?3:2,maxChests:3,roofAccess:true);
            Transform house=mapRoot.Find("Undertide_CoralHouse_"+i);
            foreach(float side in new[]{-1f,1f})
            {
                var fin=GrayBox(house,"Undertide_CoralFin",new Vector3(side*11.3f,7,0),new Vector3(1.5f,14,3),i%2==0?peach:coral,false);fin.transform.localRotation=Quaternion.Euler(0,0,side*12);
            }
        }
        BuildTidePalaceCourts(root,coral,pearl,teal);
        // Fountain at the southern palace approach; low lip is easy to step over.
        GrayBox(root,"Undertide_FountainBasin",new Vector3(0,.2f,0),new Vector3(10,.4f,7),teal);
        GrayBox(root,"Undertide_FountainWater",new Vector3(0,.42f,0),new Vector3(9,.05f,6),water,false);
        GrayBox(root,"Undertide_FountainJet",new Vector3(0,3,0),new Vector3(.45f,5,.45f),water,false);
        for(int i=0;i<12;i++)
        {
            float a=i*Mathf.PI*2/12;Vector3 p=new Vector3(Mathf.Cos(a)*96,0,Mathf.Sin(a)*96);
            GrayBox(root,"Undertide_CoralPlanter",p+Vector3.up*.75f,new Vector3(4,1.5f,4),teal);
            for(int j=-1;j<=1;j++)
            {
                var branch=GrayBox(root,"Undertide_CoralBranch",p+new Vector3(j,3,0),new Vector3(.7f,4+j*.5f,.7f),coral);
                branch.transform.localRotation=Quaternion.Euler(0,0,j*25);
            }
            if(i%3==0)CreateLootChest(root,p+new Vector3(5,.16f,0));
        }
        GrayText(root,"UNDERTIDE CITY",new Vector3(0,7,-96),2.7f);
        GrayText(root,"WATER WALLS LIFT YOU TO THE SURFACE",new Vector3(0,4,-96),1.1f);
    }
    private void PaintUndertideMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float dx=(Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1))-lakeCenter.x)*mapScale;
            float dz=(Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1))-lakeCenter.y)*mapScale;
            float r=Mathf.Sqrt(dx*dx+dz*dz);if(r>117)continue;
            Color col=r>103?new Color(.08f,.68f,.83f):Mathf.Abs(dx)<3||Mathf.Abs(dz)<3?new Color(.12f,.5f,.65f):new Color(.65f,.74f,.66f);
            // New curved roof silhouettes preserve their open centres on the satellite map.
            float shell=Mathf.Min(Mathf.Min((dx+45)*(dx+45)+(dz-40)*(dz-40),(dx-45)*(dx-45)+(dz-40)*(dz-40)),
                Mathf.Min((dx+72)*(dx+72)+dz*dz,(dx-72)*(dx-72)+dz*dz));
            if((r>18&&r<27)||(shell>7.8f*7.8f&&shell<15*15))col=new Color(.09f,.42f,.46f);
            pixels[y*width+x]=col;
        }
    }
}
