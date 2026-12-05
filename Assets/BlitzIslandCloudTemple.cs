using UnityEngine;

public partial class BlitzIslandGenerator
{
    public const float CloudTempleHeight=110f;
    public Vector3 CloudTempleWorldCenter=>new Vector3(pondCenter.x*mapScale+40,CloudTempleHeight,pondCenter.y*mapScale);
    public Vector3 CloudWaterfallBase=>new Vector3(pondCenter.x*mapScale,0,pondCenter.y*mapScale);
    public bool TryCloudWaterfallLift(Vector3 p,out Vector3 velocity)
    {
        Vector3 d=p-CloudWaterfallBase;velocity=Vector3.zero;
        if(Mathf.Abs(d.z)>5||p.y< -3)return false;
        // Clear the arrival opening before gently carrying the rider onto the east landing.
        if(p.y>CloudTempleHeight+.3f&&p.y<CloudTempleHeight+9&&d.x> -5&&d.x<16)
        {velocity=new Vector3(24,3,0);return true;}
        if(Mathf.Abs(d.x)<4.5f&&p.y<=CloudTempleHeight+.5f)
        {velocity=Vector3.up*20;return true;}
        return false;
    }
    private static bool CloudIslandContains(float x,float z)
    {
        float nx=x/105f,nz=z/84f,a=Mathf.Atan2(nz,nx);
        return Mathf.Sqrt(nx*nx+nz*nz)<1+.055f*Mathf.Cos(a*12)+.025f*Mathf.Cos(a*7);
    }
    private void BuildCloudBody(Transform root,Material cloud)
    {
        var xs=new System.Collections.Generic.SortedSet<float>();var zs=new System.Collections.Generic.SortedSet<float>();
        for(int x=-117;x<=117;x+=3)xs.Add(x);for(int z=-99;z<=99;z+=3)zs.Add(z);
        xs.Add(-48);xs.Add(-31);zs.Add(-8);zs.Add(8);
        float[] xx=new float[xs.Count],zz=new float[zs.Count];xs.CopyTo(xx);zs.CopyTo(zz);
        var v=new System.Collections.Generic.List<Vector3>();var t=new System.Collections.Generic.List<int>();
        for(int j=0;j<zz.Length-1;j++)for(int i=0;i<xx.Length-1;i++)
        {
            float x=(xx[i]+xx[i+1])*.5f,z=(zz[j]+zz[j+1])*.5f;
            if(!CloudIslandContains(x,z)||(x> -48&&x< -31&&z> -8&&z<8))continue;
            int k=v.Count;
            v.AddRange(new[]{new Vector3(xx[i],0,zz[j]),new Vector3(xx[i+1],0,zz[j]),new Vector3(xx[i],0,zz[j+1]),new Vector3(xx[i+1],0,zz[j+1])});
            t.AddRange(new[]{k,k+2,k+1,k+1,k+2,k+3});
        }
        var mesh=new Mesh();mesh.name="CloudTemple_SolidCloudTop";mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;mesh.SetVertices(v);mesh.SetTriangles(t,0);mesh.RecalculateNormals();mesh.RecalculateBounds();
        var body=new GameObject("CloudTemple_SolidCloudTop");body.transform.SetParent(root,false);body.AddComponent<MeshFilter>().sharedMesh=mesh;body.AddComponent<MeshRenderer>().sharedMaterial=cloud;body.AddComponent<MeshCollider>().sharedMesh=mesh;
        void Puff(Vector3 at,Vector3 size)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Sphere);go.name="CloudTemple_CloudBank";go.transform.SetParent(root,false);go.transform.localPosition=at;go.transform.localScale=size;go.GetComponent<Renderer>().sharedMaterial=cloud;UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        }
        // A thick, lobed cloud silhouette replaces the marble plate and its small ring of cloud puffs.
        for(int i=0;i<40;i++)
        {
            float a=i*Mathf.PI*2/40;
            Puff(new Vector3(Mathf.Cos(a)*96,-13,Mathf.Sin(a)*76),new Vector3(34,26,31));
        }
        foreach(float x in new[]{-64f,0f,64f})foreach(float z in new[]{-42f,0f,42f})
        {
            if(x< -30&&Mathf.Abs(z)<20)continue;
            Puff(new Vector3(x,-19,z),new Vector3(90,36,76));
        }
    }
    private void BuildCloudTemple()
    {
        Material marble=CreateMat(new Color(.91f,.91f,.84f)),gold=CreateMat(new Color(.86f,.65f,.19f),.55f);
        Material cloud=CreateMat(new Color(.96f,.97f,1)),blue=CreateMat(new Color(.11f,.58f,.86f),.75f);
        ApplyProceduralTexture(blue,MakeFortniteTexture("CloudTemple_Water",new Color(.08f,.45f,.78f),new Color(.60f,.90f,1),6),new Vector2(2,12));
        Transform root=new GameObject("CloudTemple").transform;root.SetParent(mapRoot,false);root.localPosition=CloudTempleWorldCenter;
        root.gameObject.AddComponent<UndertideWaterFlow>().water=blue;BuildCloudBody(root,cloud);
        GrayBox(root,"CloudTemple_ArrivalWalk",new Vector3(-22,.035f,0),new Vector3(16,.07f,11),gold,false);
        foreach(float x in new[]{-18f,50f})foreach(float z in new[]{-24f,-12f,12f,24f,42f})
        {
            GrayBox(root,"CloudTemple_ColumnBase",new Vector3(x,.3f,z),new Vector3(4,.6f,4),gold);
            var column=GameObject.CreatePrimitive(PrimitiveType.Cylinder);column.name="CloudTemple_MarbleColumn";column.transform.SetParent(root,false);column.transform.localPosition=new Vector3(x,15.7f,z);column.transform.localScale=new Vector3(2.5f,15.3f,2.5f);column.GetComponent<Renderer>().sharedMaterial=marble;
            GrayBox(root,"CloudTemple_ColumnCapital",new Vector3(x,31.3f,z),new Vector3(4,1.2f,4),gold);
        }
        GrayBox(root,"CloudTemple_Roof",new Vector3(16,32.5f,10),new Vector3(76,1.5f,78),marble);
        GrayBox(root,"CloudTemple_GoldenCornice",new Vector3(16,33.6f,10),new Vector3(77,.5f,79),gold);
        GrayBox(root,"CloudTemple_SetbackRoof",new Vector3(16,35,10),new Vector3(64,2,66),marble);
        GrayBox(root,"CloudTemple_GoldenCrown",new Vector3(16,36.3f,10),new Vector3(55,.6f,57),gold);
        GrayBox(root,"CloudTemple_ShrineDais",new Vector3(16,.2f,24),new Vector3(18,.4f,18),marble);
        GrayBox(root,"CloudTemple_Altar",new Vector3(16,1.8f,28),new Vector3(7,3.2f,3),gold);
        for(int i=0;i<48;i++)
        {
            float a=i*Mathf.PI*2/48;var halo=GrayBox(root,"CloudTemple_Halo",new Vector3(16+Mathf.Cos(a)*9,46+Mathf.Sin(a)*9,10),new Vector3(1.4f,.65f,.65f),gold,false);halo.transform.localRotation=Quaternion.Euler(0,0,a*Mathf.Rad2Deg+90);
        }
        // Four enterable sky buildings use the same tested interiors and rooftop ramps as the ground towns.
        Vector2[] sites={new Vector2(-64,-38),new Vector2(-64,38),new Vector2(66,-38),new Vector2(66,38)};
        string[] names={"Sky Library","Pilgrim House","Halo Reliquary","Star Observatory"};
        for(int i=0;i<sites.Length;i++)
        {
            Vector2 p=new Vector2((CloudTempleWorldCenter.x+sites[i].x)/mapScale,(CloudTempleWorldCenter.z+sites[i].y)/mapScale);
            string label="CloudTemple_"+names[i].Replace(" ","");float yaw=sites[i].y>0?180:0;
            CreateFortniteHouse(p,new Vector2(20,20),8,yaw,marble,gold,label,false,false,stories:2,maxChests:3,roofAccess:true,baseWorldY:CloudTempleHeight);
            Transform building=mapRoot.Find(label);
            GrayBox(building,"CloudTemple_BuildingSign",new Vector3(0,3.2f,9.3f),new Vector3(16,1.5f,.3f),gold,false);
            GrayText(building,names[i].ToUpperInvariant(),new Vector3(0,3.2f,9.5f),1.3f,180);
        }
        // The waterfall, arrival shaft and lake stay in their existing positions.
        GrayBox(root,"CloudTemple_Waterfall",new Vector3(-40,-55,0),new Vector3(9,110,10),blue,false);
        foreach(float x in new[]{-43f,-40f,-37f})GrayBox(root,"CloudTemple_FoamStream",new Vector3(x,-55,-5.05f),new Vector3(.3f,110,.08f),cloud,false);
        GrayBox(root,"CloudTemple_LakeSplash",new Vector3(-40,-109.85f,0),new Vector3(15,.2f,16),blue,false);
        GrayText(root,"CLOUD TEMPLE",new Vector3(16,33,-29.2f),3.2f);
        GrayText(root,"RIDE THE WATERFALL",new Vector3(-39,-103,-5.3f),1.5f);
        foreach(Vector3 p in new[]{new Vector3(-20,.16f,-62),new Vector3(-20,.16f,62),new Vector3(36,.16f,-62),new Vector3(36,.16f,62),new Vector3(-4,.16f,24),new Vector3(32,.16f,24),new Vector3(90,.16f,0),new Vector3(-82,.16f,0)})CreateLootChest(root,p);
        var nav=new PigBuildingNav("CloudTemple",root,210,168,37,0,37,1);
        int entrance=nav.AddNode(root.TransformPoint(new Vector3(-25,.15f,0)),-1);nav.exits.Add(entrance);
        int middle=nav.AddNode(root.TransformPoint(new Vector3(16,.15f,0)),0);nav.rooms.Add(middle);nav.Link(entrance,middle);
        int east=nav.AddNode(root.TransformPoint(new Vector3(82,.15f,0)),0);nav.rooms.Add(east);nav.Link(middle,east);
        foreach(float side in new[]{-1f,1f})
        {
            int node=nav.AddNode(root.TransformPoint(new Vector3(0,.15f,side*62)),0);nav.rooms.Add(node);nav.Link(middle,node);
            int corner=nav.AddNode(root.TransformPoint(new Vector3(36,.15f,side*62)),0);nav.rooms.Add(corner);nav.Link(node,corner);
        }
        buildingNavs.Add(nav);
        BuildCloudFightingSpaces(root,marble,gold,nav);
        PigLobbyBackdrop.Capture(mapRoot, CloudTempleWorldCenter);
    }
    private void PaintCloudTempleMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float wx=Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1))*mapScale,wz=Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1))*mapScale;
            Vector3 c=CloudTempleWorldCenter;
            if(CloudIslandContains(wx-c.x,wz-c.z))pixels[y*width+x]=new Color(.96f,.97f,1f);
        }
    }
}
