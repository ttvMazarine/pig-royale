using UnityEngine;

public partial class BlitzIslandGenerator
{
    private static readonly Vector2 OldTownCenter=new Vector2(-300,-430);
    // Map coordinates place homesteads across the expanded desert, beyond the original main street.
    private static readonly Vector2[] OldTownHomeSites={
        new Vector2(-480,-405),new Vector2(-430,-465),new Vector2(-360,-510),
        new Vector2(-305,-540),new Vector2(-225,-525),new Vector2(-170,-465),
        new Vector2(-175,-395),new Vector2(-420,-365),new Vector2(-240,-350)
    };
    private float OldTownExtent(float x,float z)
    {
        float dx=(x-OldTownCenter.x)*mapScale/108f,dz=(z-OldTownCenter.y)*mapScale/87f;
        return Mathf.Sqrt(dx*dx+dz*dz);
    }
    private bool IsOldTownSand(float x,float z)
    {
        // Follow the marked southwest headland: a curved inland edge, coast on the west/south,
        // and the west bank of the river/estuary on the east. Building grading stays unchanged.
        float northEdge=-315f-(x+320f)*(x+320f)*.001f;
        float eastEdge=z< -470f?-108f+(z+470f)*.65f:-108f;
        return z<northEdge && x<eastEdge && GetCoastSignedDistance(x,z)>=0f;
    }
    private float ApplyOldTownTerrain(float x,float z,float original)
    {
        float weight=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((OldTownExtent(x,z)-.95f)/.23f));
        foreach(Vector2 home in OldTownHomeSites)
        {
            float distance=Vector2.Distance(new Vector2(x,z),home)*mapScale;
            weight=Mathf.Max(weight,1-Mathf.SmoothStep(0,1,Mathf.Clamp01((distance-16f)/9f)));
        }
        weight*=Mathf.SmoothStep(0,1,Mathf.Clamp01((GetCoastSignedDistance(x,z)-10f)/20f));
        return Mathf.Lerp(original,12f,weight);
    }
    private void BuildOldTown()
    {
        Material timber=CreateMat(new Color(.47f,.27f,.12f)),lightWood=CreateMat(new Color(.69f,.47f,.24f));
        Material darkWood=CreateMat(new Color(.24f,.13f,.065f)),trim=CreateMat(new Color(.84f,.72f,.48f));
        Material iron=CreateMat(new Color(.18f,.19f,.17f)),gold=CreateMat(new Color(.92f,.64f,.15f));
        ApplyProceduralTexture(timber,MakeFortniteTexture("OldTown_Planks",new Color(.47f,.27f,.12f),new Color(.32f,.17f,.07f),5),new Vector2(5,5));
        ApplyProceduralTexture(lightWood,MakeFortniteTexture("OldTown_LightPlanks",new Color(.69f,.47f,.24f),new Color(.49f,.30f,.12f),5),new Vector2(5,5));
        Transform root=new GameObject("OldTown").transform;root.SetParent(mapRoot,false);root.localPosition=new Vector3(OldTownCenter.x*mapScale,12*propScale,OldTownCenter.y*mapScale);
        Vector3[] blocks={new Vector3(-32,-40,2),new Vector3(32,-40,2),new Vector3(-32,0,1),new Vector3(32,0,3),new Vector3(-32,40,1),new Vector3(32,40,1),new Vector3(0,68,2),new Vector3(-76,43,1)};
        string[] names={"Saloon","Bank","General Store","Frontier Hotel","Gunsmith","Post Office","Sheriff Office","Livery Stable"};
        for(int i=0;i<blocks.Length;i++)
        {
            Vector3 b=blocks[i];int stories=(int)b.z;float yaw=i==6?180:b.x<0?90:270;
            string name="OldTown_"+names[i].Replace(" ","");
            CreateFortniteHouse(OldTownCenter+new Vector2(b.x,b.y)/mapScale,new Vector2(i==7?24:23,i==7?27:23),8,yaw,i%2==0?timber:lightWood,darkWood,name,false,false,stories:stories,maxChests:3,openPlan:i==0||i==1||i==6);
            Transform building=mapRoot.Find(name);float width=(i==7?24:23)*.9f,depth=(i==7?27:23)*.9f;
            float facadeHeight=stories*4.095f+1.8f;
            // Tall wooden false fronts, cream posts and broad covered porches form the frontier street.
            GrayBox(building,"OldTown_FalseFront",new Vector3(0,facadeHeight-.9f,depth*.5f+.15f),new Vector3(width+.6f,2.4f,.4f),i%2==0?timber:lightWood);
            GrayBox(building,"OldTown_FacadeCornice",new Vector3(0,facadeHeight+.35f,depth*.5f+.15f),new Vector3(width+1,.28f,.7f),trim,false);
            GrayBox(building,"OldTown_Boardwalk",new Vector3(0,.10f,depth*.5f+2.1f),new Vector3(width+2,.2f,4.2f),lightWood);
            GrayBox(building,"OldTown_PorchRoof",new Vector3(0,3.2f,depth*.5f+2.1f),new Vector3(width+2,.25f,4.8f),darkWood);
            foreach(float x in new[]{-width*.46f,width*.46f})GrayBox(building,"OldTown_PorchPost",new Vector3(x,1.6f,depth*.5f+4),new Vector3(.22f,3.2f,.22f),trim);
            GrayBox(building,"OldTown_ShopSign",new Vector3(0,4,depth*.5f+.45f),new Vector3(width*.85f,1.6f,.3f),darkWood,false);
            GrayText(building,names[i].ToUpperInvariant(),new Vector3(0,4,depth*.5f+.63f),1.5f,180);
            // Rails flank the entrance without narrowing its central approach.
            foreach(float side in new[]{-1f,1f})
            {
                GrayBox(building,"OldTown_PorchRail",new Vector3(side*width*.34f,1.05f,depth*.5f+4),new Vector3(width*.25f,.15f,.16f),trim);
                GrayBox(building,"OldTown_HitchingPost",new Vector3(side*width*.4f,.9f,depth*.5f+6),new Vector3(.25f,1.8f,.25f),darkWood);
            }
            if(i==6)
            {
                // A five-point sheriff star crowns the office front.
                for(int point=0;point<5;point++)
                {
                    float a=point*Mathf.PI*2/5;
                    var ray=GrayBox(building,"OldTown_SheriffStar",new Vector3(Mathf.Sin(a)*.55f,facadeHeight-.9f+Mathf.Cos(a)*.55f,depth*.5f+.45f),new Vector3(.35f,1.5f,.12f),gold,false);
                    ray.transform.localRotation=Quaternion.Euler(0,0,-point*72);
                }
                // Visible barred cells sit beside the open main door.
                foreach(float x in new[]{-7f,-5.8f,-4.6f})GrayBox(building,"OldTown_JailBars",new Vector3(x,1.7f,depth*.5f+.3f),new Vector3(.12f,2.1f,.12f),iron);
            }
        }
        // Detached homesteads turn the larger desert into several small residential pockets.
        for(int i=0;i<OldTownHomeSites.Length;i++)
        {
            Vector2 site=OldTownHomeSites[i],toward=OldTownCenter-site;
            float yaw=Mathf.Atan2(toward.x,toward.y)*Mathf.Rad2Deg;
            string label="OldTown_Homestead_"+(i+1).ToString("00");
            CreateFortniteHouse(site,new Vector2(20,20),8,yaw,i%2==0?lightWood:timber,darkWood,label,false,false,stories:i%3==0?2:1,maxChests:2,roofAccess:true,roofChest:true,openPlan:true);
            Transform home=mapRoot.Find(label);
            GrayBox(home,"OldTown_HomePorch",new Vector3(0,.1f,11),new Vector3(20,.2f,4),lightWood);
            GrayBox(home,"OldTown_HomeCanopy",new Vector3(0,3.2f,11),new Vector3(20,.25f,4.6f),darkWood);
            foreach(float side in new[]{-1f,1f})
            {
                GrayBox(home,"OldTown_HomePorchPost",new Vector3(side*8.5f,1.6f,12.7f),new Vector3(.22f,3.2f,.22f),trim);
                GrayBox(home,"OldTown_HomePorchRail",new Vector3(side*6.5f,1.05f,12.7f),new Vector3(4,.15f,.16f),trim);
                GrayBox(home,"OldTown_HomeYardRail",new Vector3(side*11,.9f,-1),new Vector3(.18f,.18f,10),timber);
                foreach(float z in new[]{-6f,4f})GrayBox(home,"OldTown_HomeYardPost",new Vector3(side*11,.6f,z),new Vector3(.2f,1.2f,.2f),timber);
            }
            GrayBox(home,"OldTown_HomeSupplyBox",new Vector3(-6,.65f,-11),new Vector3(2,1.3f,2),timber);
        }
        // Water tower and wagons provide landmarks and cover at the ends of the street.
        foreach(float x in new[]{-1f,1f})foreach(float z in new[]{-1f,1f})GrayBox(root,"OldTown_WaterTowerLeg",new Vector3(76+x*3,5,54+z*3),new Vector3(.55f,10,.55f),darkWood);
        GrayBox(root,"OldTown_WaterTank",new Vector3(76,12,54),new Vector3(9,5,9),timber);
        GrayBox(root,"OldTown_WaterTankLid",new Vector3(76,14.7f,54),new Vector3(10,.4f,10),darkWood);
        foreach(float z in new[]{-64f,0f})
        {
            Transform wagon=new GameObject("OldTown_Wagon").transform;wagon.SetParent(root,false);wagon.localPosition=new Vector3(z<0?65:-75,0,z);
            GrayBox(wagon,"WagonBed",new Vector3(0,1,0),new Vector3(3.5f,.4f,6),lightWood);
            foreach(float side in new[]{-1f,1f})GrayBox(wagon,"WagonSide",new Vector3(side*1.7f,1.6f,0),new Vector3(.2f,1,6),timber);
            foreach(float x in new[]{-1.9f,1.9f})foreach(float axle in new[]{-2f,2f})
            {
                var wheel=GameObject.CreatePrimitive(PrimitiveType.Cylinder);wheel.name="OldTown_WagonWheel";wheel.transform.SetParent(wagon,false);wheel.transform.localPosition=new Vector3(x,.7f,axle);wheel.transform.localRotation=Quaternion.Euler(0,0,90);wheel.transform.localScale=new Vector3(1.4f,.12f,1.4f);wheel.GetComponent<Renderer>().sharedMaterial=darkWood;
            }
        }
        foreach(float x in new[]{-69f,69f})foreach(float z in new[]{-47f,-5f,20f})
        {
            GrayBox(root,"OldTown_SupplyCrate",new Vector3(x,.75f,z),new Vector3(2,1.5f,2),timber);
            CreateLootChest(root,new Vector3(x+3,.16f,z));
        }
        // Small cactus clusters sit clear of the street and doorways.
        foreach(Vector2 p in new[]{new Vector2(-86,-48),new Vector2(87,-30),new Vector2(83,20),new Vector2(-73,70)})
        {
            Material cactus=CreateMat(new Color(.23f,.39f,.15f));
            GrayBox(root,"OldTown_Cactus",new Vector3(p.x,2,p.y),new Vector3(.9f,4,.9f),cactus);
            GrayBox(root,"OldTown_CactusArm",new Vector3(p.x+1,2.2f,p.y),new Vector3(2,.5f,.6f),cactus);
            GrayBox(root,"OldTown_CactusTip",new Vector3(p.x+1.8f,2.9f,p.y),new Vector3(.6f,1.8f,.6f),cactus);
        }
        GrayBox(root,"OldTown_EntranceSign",new Vector3(0,6,-73),new Vector3(22,2.5f,.4f),darkWood);
        foreach(float x in new[]{-11f,11f})GrayBox(root,"OldTown_EntrancePost",new Vector3(x,3,-73),new Vector3(.4f,6,.4f),timber);
        GrayText(root,"OLD TOWN",new Vector3(0,6,-73.24f),2.5f);
        BuildOldTownInteriors(timber,lightWood,darkWood,iron,gold);
    }
    private void PaintOldTownMiniMap(Color[] pixels,int width,int height)
    {
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            float ux=Mathf.Lerp(-WORLD_HALF_W,WORLD_HALF_W,(float)x/(width-1)),uz=Mathf.Lerp(-WORLD_HALF_L,WORLD_HALF_L,(float)y/(height-1));
            if(IsOldTownSand(ux,uz)&&GetUnscaledTerrainHeight(ux,uz)>.15f)pixels[y*width+x]=new Color(.83f,.67f,.39f);
        }
    }
}
