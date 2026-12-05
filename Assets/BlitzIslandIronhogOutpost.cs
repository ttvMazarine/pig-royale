using UnityEngine;
public partial class BlitzIslandGenerator
{
    private static readonly Vector2 IronhogCenter=new Vector2(-610,75);
    private float[] ironhogShore;
    private float IronhogShoreX(float z)
    {
        if(ironhogShore==null)
        {
            ironhogShore=new float[43];
            for(int i=0;i<43;i++)ironhogShore[i]=FindCoastlineAlong(new Vector2(-500,-130+i*10),Vector2.left,290).x;
        }
        float t=Mathf.Clamp((z+130)/10,0,42);int k=Mathf.Min((int)t,41);
        return Mathf.Lerp(ironhogShore[k],ironhogShore[k+1],t-k);
    }
    private Vector2 IronhogMapPoint(float x,float z)
    {
        float mapZ=IronhogCenter.y+z/mapScale;
        return new Vector2(IronhogShoreX(mapZ)+86+x/mapScale,mapZ);
    }
    private bool IsIronhogGround(float x,float z)
    {
        float dx=(x-IronhogShoreX(z)-86)*mapScale;
        bool section=z>185||(z>40&&z<145)||z< -25;
        return z> -120&&z<275&&GetCoastSignedDistance(x,z)>18&&((Mathf.Abs(dx)<49&&section)||Mathf.Abs(dx-8)<4);
    }
    private float ApplyIronhogTerrain(float x,float z,float original)
    {
        float dx=(x-IronhogShoreX(z)-86)*mapScale,dz=(z-IronhogCenter.y)*mapScale;
        float weight=Mathf.Clamp01(Mathf.Min((54-Mathf.Abs(dx))/10,Mathf.Min((z+130)*mapScale/18,(285-z)*mapScale/18)));
        weight=Mathf.SmoothStep(0,1,weight)*Mathf.SmoothStep(0,1,Mathf.Clamp01((GetCoastSignedDistance(x,z)-10)/20));
        float trench=(1-Mathf.SmoothStep(0,1,Mathf.Clamp01((Mathf.Abs(dz+134)-3)/3)))*(1-Mathf.SmoothStep(0,1,Mathf.Clamp01((Mathf.Abs(dx)-32)/15)));
        return Mathf.Lerp(original,(5.4f-1.8f*trench)/propScale,weight);
    }
    private void BuildIronhogOutpost()
    {
        Material olive=CreateMat(new Color(.30f,.34f,.19f)),concrete=CreateMat(new Color(.43f,.44f,.38f)),metal=CreateMat(new Color(.20f,.24f,.23f),.35f);
        Material tan=CreateMat(new Color(.62f,.55f,.35f)),white=CreateMat(new Color(.83f,.83f,.73f)),red=CreateMat(new Color(.64f,.13f,.08f));
        Transform root=new GameObject("IronhogOutpost").transform;root.SetParent(mapRoot,false);root.localPosition=new Vector3(IronhogCenter.x*mapScale,5.4f,IronhogCenter.y*mapScale);
        Vector3[] sites={new Vector3(16,120,3),new Vector3(-20,-100,1),new Vector3(22,-100,1),new Vector3(-22,52,2),new Vector3(24,52,2)};
        string[] labels={"Command","WestBunker","EastBunker","WestBarracks","EastBarracks"};
        for(int i=0;i<sites.Length;i++)
        {
            Vector3 b=sites[i];float yaw=i==1||i==2?180:0;
            string name="Ironhog_"+labels[i];
            CreateFortniteHouse(IronhogMapPoint(b.x,b.y),new Vector2(24,24),8,yaw,i<3?concrete:olive,metal,name,false,false,stories:(int)b.z,maxChests:3,roofAccess:true);
            Transform house=mapRoot.Find(name);
            GrayBox(house,"Ironhog_EntryCanopy",new Vector3(0,3,12),new Vector3(9,.3f,3),metal);
            GrayBox(house,"Ironhog_Sign",new Vector3(0,3.6f,11.1f),new Vector3(18,1.4f,.25f),white,false);
            GrayText(house,labels[i].ToUpperInvariant(),new Vector3(0,3.6f,11.3f),1.25f,180);
            if(i==1||i==2)
            {
                foreach(float side in new[]{-1f,1f})GrayBox(house,"Ironhog_BunkerButtress",new Vector3(side*11.3f,1.9f,0),new Vector3(1,3.8f,19),olive);
            }
        }
        // Radar is offset from the command building's rooftop ramp and loot positions.
        Transform command=mapRoot.Find("Ironhog_Command");
        GrayBox(command,"Ironhog_RadarMast",new Vector3(0,16,-6),new Vector3(.5f,8,.5f),metal);
        var dish=GameObject.CreatePrimitive(PrimitiveType.Sphere);dish.name="Ironhog_RadarDish";dish.transform.SetParent(command,false);dish.transform.localPosition=new Vector3(0,21,-6);dish.transform.localScale=new Vector3(9,5,.6f);dish.transform.localRotation=Quaternion.Euler(20,35,0);dish.GetComponent<Renderer>().sharedMaterial=white;UnityEngine.Object.DestroyImmediate(dish.GetComponent<Collider>());
        Transform hangar=new GameObject("Ironhog_Hangar").transform;hangar.SetParent(root,false);hangar.localPosition=new Vector3(-20,0,0);
        GrayBox(hangar,"Ironhog_HangarFloor",new Vector3(0,.04f,0),new Vector3(42,.08f,48),concrete);
        foreach(float side in new[]{-1f,1f})
        {
            GrayBox(hangar,"Ironhog_HangarSide",new Vector3(side*21,7,0),new Vector3(.6f,14,48),olive);
            foreach(float z in new[]{-24f,24f})GrayBox(hangar,"Ironhog_HangarDoorWing",new Vector3(side*15,7,z),new Vector3(12,14,.6f),olive);
        }
        foreach(float z in new[]{-24f,24f})GrayBox(hangar,"Ironhog_HangarLintel",new Vector3(0,12,z),new Vector3(18,4,.6f),metal);
        GrayBox(hangar,"Ironhog_HangarRoof",new Vector3(0,14.2f,0),new Vector3(44,.4f,50),metal);
        GrayBox(hangar,"Ironhog_HangarSign",new Vector3(0,11,-24.4f),new Vector3(19,2,.3f),white,false);GrayText(hangar,"IRONHOG AIR DEPOT",new Vector3(0,11,-24.6f),1.6f);
        foreach(float side in new[]{-1f,1f})foreach(float z in new[]{-12f,8f})GrayBox(hangar,"Ironhog_HangarCargo",new Vector3(side*14,1.5f,z),new Vector3(5,3,5),tan);
        foreach(Vector3 p in new[]{new Vector3(-13,.16f,-18),new Vector3(13,.16f,15),new Vector3(-13,.16f,18)})CreateLootChest(hangar,p);
        var nav=new PigBuildingNav("Ironhog_Hangar",hangar,42,48,14,0,14,1);
        int a=nav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,-28)),-1),bnode=nav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,28)),-1);
        int room=nav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,0)),0);nav.exits.Add(a);nav.exits.Add(bnode);nav.rooms.Add(room);nav.Link(a,room);nav.Link(room,bnode);buildingNavs.Add(nav);
        // Interrupted sandbag lines offer firing positions without sealing the flanking approaches.
        foreach(float z in new[]{-126f,-142f})foreach(float x in new[]{-35f,-15f,15f,35f})
            GrayBox(root,"Ironhog_Sandbags",new Vector3(x,.55f,z),new Vector3(9,1.1f,1.2f),tan);
        // A real lowered trench with sloping walk-out ends comes from the island terrain, not a suspended platform.
        foreach(float x in new[]{-25f,25f})CreateLootChest(root,new Vector3(x,-1.64f,-134));
        foreach(float x in new[]{-52f,52f})
        {
            foreach(float z in new[]{-140f,-108f,-76f,-44f,-12f,20f,52f,84f,116f,148f})if(!(x>0&&(z== -76f||z==84f)))GrayBox(root,"Ironhog_PerimeterFence",new Vector3(x,1.1f,z),new Vector3(.3f,2.2f,26),metal);
        }
        foreach(float x in new[]{-5f,21f})GrayBox(root,"Ironhog_MainGatePost",new Vector3(x,4,-160),new Vector3(.6f,8,.6f),metal);
        GrayBox(root,"Ironhog_MainGateSign",new Vector3(8,8,-160),new Vector3(27,3,.5f),white);GrayText(root,"IRONHOG OUTPOST",new Vector3(8,8,-160.3f),2.1f);
        foreach(Vector3 p in new[]{new Vector3(30,1.2f,0),new Vector3(-26,1.2f,110),new Vector3(-32,1.2f,-64)})
        {
            GrayBox(root,"Ironhog_SupplyContainer",p,new Vector3(6,2.4f,9),olive);
            GrayBox(root,"Ironhog_ContainerStripe",p+new Vector3(0,0,-4.55f),new Vector3(5,.45f,.06f),white,false);
        }
        foreach(Vector3 p in new[]{new Vector3(24,.16f,-9),new Vector3(-20,.16f,110),new Vector3(-24,.16f,-64)})CreateLootChest(root,p);
        // Decorative anti-air emplacement gives War Pig a recognizable landmark; it is cover, not a weapon.
        GrayBox(root,"Ironhog_TurretBase",new Vector3(28,1,-155),new Vector3(8,2,8),concrete);
        GrayBox(root,"Ironhog_TurretBody",new Vector3(28,2.7f,-155),new Vector3(5,2,4),olive);
        foreach(float x in new[]{26.8f,29.2f})
        {
            var barrel=GrayBox(root,"Ironhog_TurretBarrel",new Vector3(x,4,-159),new Vector3(.5f,.5f,8),metal);barrel.transform.localRotation=Quaternion.Euler(18,0,0);
        }
        // Distribute the three sections along the real shoreline while retaining rigid building interiors.
        foreach(Transform child in root)
        {
            Vector3 local=child.localPosition;Vector2 p=IronhogMapPoint(local.x,local.z);
            float clearance=child.GetComponent<PigLootChest>()!=null?.16f:local.y;
            child.position=new Vector3(p.x*mapScale,GetWorldHeight(p.x*mapScale,p.y*mapScale)+clearance,p.y*mapScale);
        }
        // Navigation was built before the hangar moved: replace its cached coordinate frame at the final location.
        buildingNavs.Remove(nav);
        var coastalNav=new PigBuildingNav("Ironhog_Hangar",hangar,42,48,14,0,14,1);
        int e1=coastalNav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,-28)),-1),e2=coastalNav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,28)),-1);
        int r1=coastalNav.AddNode(hangar.TransformPoint(new Vector3(0,.15f,0)),0);coastalNav.exits.Add(e1);coastalNav.exits.Add(e2);coastalNav.rooms.Add(r1);coastalNav.Link(e1,r1);coastalNav.Link(r1,e2);buildingNavs.Add(coastalNav);RegisterBespokeNavigation(hangar,coastalNav,42,48);

    }
    private void PaintIronhogMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float ux=Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1)),uz=Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1));
            if(IsIronhogGround(ux,uz))pixels[y*width+x]=new Color(.39f,.41f,.34f);
        }
    }
}
