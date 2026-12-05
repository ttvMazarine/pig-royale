using UnityEngine;

public partial class BlitzIslandGenerator
{
    private static readonly Vector2 MudFarmCenter=new Vector2(410,355);
    // Bend the district along the northeast headland; X follows the shore, Z runs inland/outward.
    private static Vector3 FarmCurve(Vector3 p) => new Vector3(p.x,p.y,p.z-p.x*p.x/220f);
    private static float FarmYaw(float x) => Mathf.Atan(x/110f)*Mathf.Rad2Deg;
    private Vector2 FarmCoordinates(float x,float z)
    {
        Vector3 p=Quaternion.Euler(0,-45,0)*new Vector3((x-MudFarmCenter.x)*mapScale,0,(z-MudFarmCenter.y)*mapScale);
        return new Vector2(p.x,p.z+p.x*p.x/220f);
    }
    // Reference outline: the whole northeast headland, from the bay shore to the east beach.
    private float FarmHeadlandWeight(float x,float z)
    {
        float south=210f+(x-405f)*(x-405f)/1800f;
        float edge=Mathf.Min((z-south)/22f,(x-235f)/22f);
        float coast=(GetCoastSignedDistance(x,z)-12f)/18f;
        return Mathf.SmoothStep(0,1,Mathf.Clamp01(Mathf.Min(edge,coast)));
    }
    private bool IsMudFarmSoil(float x,float z) => FarmHeadlandWeight(x,z)>.32f;
    private float ApplyMudFarmTerrain(float x,float z,float original)
    {
        return Mathf.Lerp(original,12f,FarmHeadlandWeight(x,z));
    }
    private void FarmGround(Transform root,string name,Vector3 at,float width,float depth,Material material)
    {
        // Small joined quads follow the bend without a rectangular platform jutting into the beach.
        var vertices=new System.Collections.Generic.List<Vector3>();var triangles=new System.Collections.Generic.List<int>();
        const int steps=32, rows=16;
        for(int row=0;row<=rows;row++)for(int i=0;i<=steps;i++)
        {
            Vector3 point=root.TransformPoint(FarmCurve(at+new Vector3(-width*.5f+width*i/steps,0,-depth*.5f+depth*row/rows)));
            point.y=GetWorldHeight(point.x,point.z)+.025f;
            vertices.Add(root.InverseTransformPoint(point));
        }
        for(int row=0;row<rows;row++)for(int i=0;i<steps;i++)
        {
            int k=row*(steps+1)+i;triangles.AddRange(new[]{k,k+steps+1,k+1,k+1,k+steps+1,k+steps+2});
        }
        var mesh=new Mesh();mesh.name="FarmCurvedSurface";mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();
        var g=new GameObject(name);g.transform.SetParent(root,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=material;g.AddComponent<MeshCollider>().sharedMesh=mesh;
    }
    private void BuildMudFarm()
    {
        Material red=CreateMat(new Color(.63f,.12f,.08f)),wood=CreateMat(new Color(.32f,.18f,.085f));
        Material cream=CreateMat(new Color(.88f,.81f,.63f)),roof=CreateMat(new Color(.17f,.21f,.21f));
        Material mud=CreateMat(new Color(.27f,.16f,.08f)),dirt=CreateMat(new Color(.42f,.29f,.13f));
        Material hay=CreateMat(new Color(.76f,.58f,.19f)),green=CreateMat(new Color(.29f,.42f,.075f));
        Transform root=new GameObject("MudFarm").transform;root.SetParent(mapRoot,false);
        root.localPosition=new Vector3(MudFarmCenter.x*mapScale,12*propScale,MudFarmCenter.y*mapScale);
        root.localRotation=Quaternion.Euler(0,45,0);
        // Soil is part of the solid island mesh; no suspended district platform.
        FarmGround(root,"Farm_EntryLane",new Vector3(0,.065f,-62),12,66,mud);
        Transform barn=new GameObject("MudFarm_ClassicBarn").transform;barn.SetParent(root,false);barn.localPosition=new Vector3(-15,0,30);
        GrayBox(barn,"Barn_Floor",new Vector3(0,.06f,0),new Vector3(38,.12f,48),wood);
        foreach(float side in new[]{-1f,1f})
        {
            GrayBox(barn,"Barn_SideWall",new Vector3(side*19,5,0),new Vector3(.5f,10,48),red);
            foreach(float z in new[]{-24f,24f})
            {
                GrayBox(barn,"Barn_DoorWing",new Vector3(side*12.5f,5,z),new Vector3(13,10,.5f),red);
                GrayBox(barn,"Barn_DoorTrim",new Vector3(side*6.1f,4,z-side*.01f),new Vector3(.35f,8,.7f),cream);
            }
            var panel=GrayBox(barn,"Barn_PitchedRoof",new Vector3(side*9.8f,13,0),new Vector3(22.9f,.4f,50),roof);
            panel.transform.localRotation=Quaternion.Euler(0,0,-side*17);
            for(int z=-23;z<=23;z+=3)GrayBox(barn,"Barn_WhiteRib",new Vector3(side*19.3f,5,z),new Vector3(.15f,10,.18f),cream,false);
        }
        foreach(float z in new[]{-24f,24f})
        {
            GrayBox(barn,"Barn_DoorLintel",new Vector3(0,9,z),new Vector3(12,2,.5f),red);
            // Triangular gables close the pitched roof above the barn doors.
            var mesh=new Mesh();mesh.vertices=new[]{new Vector3(-19,10,z),new Vector3(19,10,z),new Vector3(0,16,z)};
            mesh.triangles=z<0?new[]{2,1,0}:new[]{0,1,2};mesh.RecalculateNormals();
            var g=new GameObject("Barn_Gable");g.transform.SetParent(barn,false);g.AddComponent<MeshFilter>().sharedMesh=mesh;g.AddComponent<MeshRenderer>().sharedMaterial=red;g.AddComponent<MeshCollider>().sharedMesh=mesh;
            GrayBox(barn,"Barn_WhiteHeader",new Vector3(0,8,z+(z>0?.4f:-.4f)),new Vector3(12.5f,.35f,.3f),cream,false);
        }
        GrayText(barn,"MUD FARM",new Vector3(0,11,-24.15f),2f);
        foreach(float x in new[]{-13f,13f})foreach(float z in new[]{4f,15f})
            GrayBox(barn,"Barn_HayBale",new Vector3(x,1,z),new Vector3(5,2,3),hay);
        foreach(Vector3 p in new[]{new Vector3(-11,5.56f,11),new Vector3(11,5.56f,11)})CreateLootChest(barn,p);
        CreateFortniteHouse(new Vector2(root.TransformPoint(FarmCurve(new Vector3(-66,0,-32))).x,root.TransformPoint(FarmCurve(new Vector3(-66,0,-32))).z)/mapScale,new Vector2(25,24),8,45+FarmYaw(-66),cream,roof,"MudFarm_Farmhouse",stories:2,maxChests:3,roofAccess:true);
        CreateFortniteHouse(new Vector2(root.TransformPoint(FarmCurve(new Vector3(65,0,60))).x,root.TransformPoint(FarmCurve(new Vector3(65,0,60))).z)/mapScale,new Vector2(22,20),8,225+FarmYaw(65),red,roof,"MudFarm_FeedStore",stories:1,maxChests:2,roofAccess:true);
        // Two muddy paddocks have wide, unblocked gaps facing the central yard.
        foreach(float z in new[]{-12f,28f})
        {
            FarmGround(root,"Farm_MudPen",new Vector3(53,.08f,z),46,30,mud);
            foreach(float edge in new[]{z-16,z+16})FarmFence(root,new Vector3(29,0,edge),new Vector3(77,0,edge),wood);
            FarmFence(root,new Vector3(77,0,z-16),new Vector3(77,0,z+16),wood);
            FarmFence(root,new Vector3(29,0,z-16),new Vector3(29,0,z-6),wood);FarmFence(root,new Vector3(29,0,z+6),new Vector3(29,0,z+16),wood);
            GrayBox(root,"Farm_WaterTrough",new Vector3(68,.6f,z+9),new Vector3(6,1.2f,2),roof);
            CreateLootChest(root,new Vector3(66,.16f,z-8));
        }
        // Crop strips leave footpaths between rows and a broad route to the barn.
        foreach(float x in new[]{-53f,44f})
        {
            FarmGround(root,"Farm_TilledField",new Vector3(x,.085f,-66),54,34,mud);
            for(int row=-2;row<=2;row++)for(int col=-7;col<=7;col++)
                GrayBox(root,"Farm_Crops",new Vector3(x+col*3,.7f,-66+row*6),new Vector3(.6f,1.25f,.6f),green,false);
        }
        var silo=GameObject.CreatePrimitive(PrimitiveType.Cylinder);silo.name="Farm_Silo";silo.transform.SetParent(root,false);silo.transform.localPosition=new Vector3(-53,10,56);silo.transform.localScale=new Vector3(13,10,13);silo.GetComponent<Renderer>().sharedMaterial=cream;
        GrayBox(root,"Farm_SiloCap",new Vector3(-53,20.2f,56),new Vector3(14,.6f,14),roof);
        foreach(float z in new[]{-8f,2f,12f})GrayBox(root,"Farm_HayStack",new Vector3(-85,1.5f,z),new Vector3(7,3,5),hay);
        CreateLootChest(root,new Vector3(-80,.16f,22));CreateLootChest(root,new Vector3(-53,.16f,69));
        GrayText(root,"MUD FARM",new Vector3(0,6,-94),2.4f);
        GrayBox(root,"Farm_EntranceBoard",new Vector3(0,6,-93.7f),new Vector3(24,3,.4f),wood);
        foreach(float x in new[]{-12f,12f})GrayBox(root,"Farm_EntrancePost",new Vector3(x,3,-94),new Vector3(.5f,6,.5f),wood);
        BuildFarmFightingSpaces(root,barn,hay,wood,roof);
        // Keep buildings rigid while distributing their centres along the coastal arc.
        foreach(Transform child in root)
        {
            if(child.name=="Farm_CurvedFenceSegment")continue;
            var surface=child.GetComponent<MeshFilter>();
            if(surface!=null && surface.sharedMesh!=null && surface.sharedMesh.name=="FarmCurvedSurface")continue;
            float x=child.localPosition.x;child.localPosition=FarmCurve(child.localPosition);
            child.localRotation=Quaternion.Euler(0,FarmYaw(x),0)*child.localRotation;
            if(child.name=="Farm_Crops")
            {
                Vector3 p=child.position;p.y=GetWorldHeight(p.x,p.z)+.625f;child.position=p;
            }
        }
        BuildBarnLoftNavigation(barn);
        // Fill the northern tip and eastern shoulder, keeping the coast and central buildings clear.
        foreach(Vector2 field in new[]{new Vector2(385,472),new Vector2(510,275)})
        {
            Transform patch=new GameObject("Farm_HeadlandCropRows").transform;patch.SetParent(mapRoot,false);
            for(int row=-3;row<=3;row++)for(int col=-7;col<=7;col++)
            {
                Vector2 p=field+new Vector2(col*3.5f,row*5f);
                if(FarmHeadlandWeight(p.x,p.y)<.98f)continue;
                Vector3 pos=new Vector3(p.x*mapScale,0,p.y*mapScale);pos.y=GetWorldHeight(pos.x,pos.z)+.6f;
                GrayBox(patch,"Farm_HeadlandCrops",pos,new Vector3(.6f,1.2f,.6f),green,false);
            }
        }

    }
    private void FarmFence(Transform root,Vector3 a,Vector3 b,Material wood)
    {
        float length=Vector3.Distance(a,b);int count=Mathf.CeilToInt(length/3f);
        for(int i=0;i<=count;i++)GrayBox(root,"Farm_FencePost",Vector3.Lerp(a,b,(float)i/count)+Vector3.up,new Vector3(.3f,2,.3f),wood);
        for(int i=0;i<count;i++)foreach(float y in new[]{.65f,1.5f})
        {
            Vector3 start=FarmCurve(Vector3.Lerp(a,b,(float)i/count)),end=FarmCurve(Vector3.Lerp(a,b,(float)(i+1)/count));
            // Segmented rails are already curved, so parent them under a holder excluded from the final warp.
            Transform holder=new GameObject("Farm_CurvedFenceSegment").transform;holder.SetParent(root,false);
            var rail=GrayBox(holder,"Farm_FenceRail",(start+end)*.5f+Vector3.up*y,new Vector3(.2f,.2f,Vector3.Distance(start,end)),wood);
            rail.transform.localRotation=Quaternion.LookRotation(end-start);
        }
    }
    private void PaintMudFarmMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float ux=Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1)),uz=Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1));
            if(IsMudFarmSoil(ux,uz))pixels[y*width+x]=new Color(.43f,.31f,.17f);
        }
    }
}
