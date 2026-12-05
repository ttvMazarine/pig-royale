using UnityEngine;
using System.Collections.Generic;

public partial class BlitzIslandGenerator
{
    private Mesh countryRockMesh;
    private Material countryLeaf,countryDryLeaf,countrySoil,countryGrass;
    private readonly List<Vector3> countryOccupied=new List<Vector3>(); // world x/z, radius in y

    private bool CountryClear(Vector2 p,float radius)
    {
        if(!IsTravelCountryside(p,radius)||IsInsideAnyBuildingFootprint(p,(radius+5)/mapScale))return false;
        float x=p.x*mapScale,z=p.y*mapScale,h=GetWorldHeight(x,z);
        if(h<2||GetWaterDepth(x,z)>.05f||GetDistanceToRoadNetwork(p,out _)*mapScale<radius+7)return false;
        if(riverGrid.Distance(p,out _)*mapScale<radius+12)return false;
        foreach(Vector3 site in countryOccupied)
            if(Vector2.Distance(new Vector2(x,z),new Vector2(site.x,site.z))<site.y+radius)return false;
        foreach(Vector2 d in new[]{Vector2.right,Vector2.left,Vector2.up,Vector2.down})
            if(Mathf.Abs(GetWorldHeight(x+d.x*radius,z+d.y*radius)-h)>radius*.55f)return false;
        return true;
    }

    private void BuildCountrysideLandscape(Transform parent)
    {
        countryLeaf=CreateMat(new Color(.12f,.30f,.13f),.05f);
        countryDryLeaf=CreateMat(new Color(.36f,.40f,.16f),.05f);
        countrySoil=CreateMat(new Color(.31f,.25f,.15f),.05f);
        countryGrass=CreateMat(new Color(.27f,.39f,.13f),.05f);
        countryOccupied.Clear();
        foreach(Transform child in parent)
            countryOccupied.Add(new Vector3(child.position.x,child.name.StartsWith("RoadsideStop")?18:11,child.position.z));
        var rng=new System.Random(seed+7319);
        float R(float a,float b)=>a+(b-a)*(float)rng.NextDouble();
        int groves=0,trees=0,ridges=0,details=0;
        // Jittered regional clusters leave open meadows between them, rather than carpeting every square metre.
        for(float z=-490;z<=460;z+=68)for(float x=-540;x<=510;x+=68)
        {
            Vector2 center=new Vector2(x+R(-18,18),z+R(-18,18));
            // A road may cross a grove's centre; test each tree so both shoulders can still grow.
            if(!IsTravelCountryside(center,0))continue;
            Transform grove=TravelRoot(parent,"CountryGrove_"+groves,center,R(0,360));
            bool snow=IsFrostSnow(center.x,center.y);
            bool dry=center.y< -260;
            int count=0;
            for(int j=0;j<19;j++)
            {
                float angle=R(0,Mathf.PI*2),distance=R(7,30);
                Vector3 offset=new Vector3(Mathf.Cos(angle)*distance,0,Mathf.Sin(angle)*distance);
                if(Mathf.Abs(offset.x)<4)continue; // a generous walk-through lane in each grove
                Vector3 w=grove.TransformPoint(offset);Vector2 p=new Vector2(w.x,w.z)/mapScale;
                if(!CountryClear(p,3))continue;
                w.y=GetWorldHeight(w.x,w.z);
                CountryTree(grove,w,R(10,17),snow,dry,j%3==0);
                countryOccupied.Add(new Vector3(w.x,3,w.z));count++;trees++;
                if(j%3==0)
                {
                    CountryGroundPatch(grove,w,5,3,snow?frostSnowMat:countrySoil,"WoodlandFloor");
                    details++;
                }
            }
            if(count==0){DestroyImmediate(grove.gameObject);continue;}
            groves++;
            // Fallen timber sits at the grove edge with space around both ends.
            Vector3 log=grove.TransformPoint(new Vector3(7,0,-5));
            if(CountryClear(new Vector2(log.x,log.z)/mapScale,5))
            {
                TravelGroundBox(grove,"Country_FallenLog",new Vector3(7,0,-5),new Vector3(1.3f,1.3f,8),trunkMat);
                countryOccupied.Add(new Vector3(log.x,5,log.z));
            }
        }
        // Long, irregular outcrops make substantial cover between wooded areas.
        for(int i=0;i<310;i++)
        {
            Vector2 p=new Vector2(R(-540,530),R(-480,460));
            if(!CountryClear(p,11))continue;
            Transform ridge=TravelRoot(parent,"CountryRidge_"+ridges,p,R(0,360));
            for(int j=0;j<4;j++)
            {
                Vector3 w=ridge.TransformPoint(new Vector3(R(-1,1),0,(j-1.5f)*4));w.y=GetWorldHeight(w.x,w.z);
                CountryRock(ridge,w,new Vector3(R(4,6),R(3,6),R(5,7)),rockMat,true);
            }
            countryOccupied.Add(new Vector3(ridge.position.x,12,ridge.position.z));ridges++;
        }
        // Low, non-colliding shrubs and ground patches add texture without snagging movement.
        for(int i=0;i<1700;i++)
        {
            Vector2 p=new Vector2(R(-540,530),R(-480,460));
            if(!CountryClear(p,1.6f))continue;
            Vector3 w=new Vector3(p.x*mapScale,0,p.y*mapScale);w.y=GetWorldHeight(w.x,w.z);
            bool snow=IsFrostSnow(p.x,p.y);
            CountryGroundPatch(parent,w,R(2,5),R(2,4),snow?frostSnowMat:i%3==0?countrySoil:countryGrass,"CountryGroundDetail");
            if(i%2==0)CountryRock(parent,w,new Vector3(1.8f,.9f,1.5f),snow?frostPineMat:countryLeaf,false);
            details++;
        }
        Debug.Log($"[Countryside] {groves} groves, {trees} trees, {ridges} rock ridges, {details} ground-detail patches.");
    }

    private void CountryTree(Transform root,Vector3 world,float height,bool snow,bool dry,bool pine)
    {
        Transform tree=new GameObject("CountryTree").transform;tree.SetParent(root,false);tree.position=world;
        GrayBox(tree,"CountryTree_Trunk",new Vector3(0,height*.30f,0),new Vector3(.85f,height*.60f,.85f),trunkMat);
        if(pine||snow)
        {
            for(int i=0;i<3;i++)
            {
                float radius=height*(.28f-i*.055f);
                var crown=new GameObject("CountryTree_PineCrown");crown.transform.SetParent(tree,false);
                crown.transform.localPosition=Vector3.up*height*(.3f+i*.2f);
                crown.transform.localScale=new Vector3(radius,height*.42f,radius);
                crown.AddComponent<MeshFilter>().sharedMesh=frostConeMesh;
                crown.AddComponent<MeshRenderer>().sharedMaterial=snow&&i!=1?frostSnowMat:countryLeaf;
            }
        }
        else
        {
            for(int i=0;i<3;i++)
            {
                Vector3 at=world+new Vector3((i-1)*height*.14f,height*(.60f+(i%2)*.13f),0);
                CountryRock(tree,at,new Vector3(height*.48f,height*.40f,height*.43f),dry?countryDryLeaf:countryLeaf,false);
            }
        }
        treePositionsUnscaled.Add(new Vector2(world.x,world.z)/mapScale);
    }

    private void CountryRock(Transform root,Vector3 at,Vector3 size,Material mat,bool solid)
    {
        if(countryRockMesh==null)
        {
            var v=new List<Vector3>();var t=new List<int>();
            for(int ring=0;ring<3;ring++)for(int i=0;i<8;i++)
            {
                float a=i*Mathf.PI/4+(ring==1?.12f:0),r=ring==1?.55f:.34f;
                v.Add(new Vector3(Mathf.Cos(a)*r,ring*.45f,Mathf.Sin(a)*r));
            }
            for(int ring=0;ring<2;ring++)for(int i=0;i<8;i++)
            {int a=ring*8+i,b=ring*8+(i+1)%8;t.AddRange(new[]{a,a+8,b,b,a+8,b+8});}
            for(int i=1;i<7;i++)t.AddRange(new[]{16,16+i+1,16+i});
            countryRockMesh=new Mesh();countryRockMesh.SetVertices(v);countryRockMesh.SetTriangles(t,0);countryRockMesh.RecalculateNormals();
        }
        GameObject go=new GameObject(solid?"Country_RockCover":"Country_Foliage");go.transform.SetParent(root,false);go.transform.position=at-Vector3.up*.12f;go.transform.localScale=size;
        go.AddComponent<MeshFilter>().sharedMesh=countryRockMesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
        if(solid)go.AddComponent<MeshCollider>().sharedMesh=countryRockMesh;
    }

    private void CountryGroundPatch(Transform parent,Vector3 center,float rx,float rz,Material mat,string label)
    {
        var v=new List<Vector3>();var t=new List<int>();
        for(int ring=0;ring<=3;ring++)for(int i=0;i<12;i++)
        {
            float a=i*Mathf.PI/6,r=ring/3f*(1+.12f*Mathf.Sin(i*3.7f));
            Vector3 p=center+new Vector3(Mathf.Cos(a)*rx*r,0,Mathf.Sin(a)*rz*r);
            p.y=GetWorldHeight(p.x,p.z)+.035f;v.Add(parent.InverseTransformPoint(p));
        }
        for(int ring=0;ring<3;ring++)for(int i=0;i<12;i++)
        {int a=ring*12+i,b=ring*12+(i+1)%12;t.AddRange(new[]{a,b,a+12,b,b+12,a+12});}
        HogMesh(parent,label,v,t,mat,false);
    }

    private void BuildCountryApproach(Transform stop,Vector2 road)
    {
        // Ground-conforming stepping patches visually connect the stop to its roadside approach.
        Material soil=wallTanMat;
        Vector3 target=new Vector3(road.x*mapScale,0,road.y*mapScale);
        int steps=Mathf.CeilToInt(Vector3.Distance(stop.position,target)/3.5f);
        for(int i=0;i<steps;i++)
        {
            Vector3 p=Vector3.Lerp(stop.position,target,i/(float)steps);
            if(GetDistanceToRoadNetwork(new Vector2(p.x,p.z)/mapScale,out _)*mapScale<5)continue;
            CountryGroundPatch(stop,p,2.7f,3.2f,soil,"CountryStop_DirtApproach");
        }
    }

    private void BuildCountryStop(Transform root,int kind)
    {
        root.gameObject.AddComponent<PigCoverProp>().type=PigCoverProp.PropType.Ruin;
        if(kind==0) // large roofless farmstead, central opening and broken side wall
        {
            foreach(float x in new[]{-8f,8f})TravelGroundBox(root,"Farmstead_FrontWall",new Vector3(x,0,9),new Vector3(9,3.6f,1),wallBrickMat);
            TravelGroundBox(root,"Farmstead_WestWall",new Vector3(-12,0,0),new Vector3(1,4.2f,18),wallBrickMat);
            TravelGroundBox(root,"Farmstead_BackWall",new Vector3(-8,0,-9),new Vector3(9,3.2f,1),wallBrickMat);
            TravelGroundBox(root,"Farmstead_Chimney",new Vector3(-10,0,-7),new Vector3(2.4f,7,2.4f),rockMat);
        }
        else if(kind==1) // logging yard with an open vehicle aisle
        {
            foreach(float x in new[]{-8f,8f})for(int i=0;i<3;i++)
                TravelGroundBox(root,"Logging_TimberStack",new Vector3(x+i*.8f,0,-3),new Vector3(.75f,1.5f+i*.45f,12),trunkMat);
            GrayBox(root,"Logging_ShelterRoof",new Vector3(-8,5,5),new Vector3(8,.4f,9),roofGreenMat);
            foreach(float z in new[]{1f,9f})TravelGroundBox(root,"Logging_Post",new Vector3(-11,0,z),new Vector3(.6f,5,.6f),trunkMat);
            TravelGroundBox(root,"Logging_SupplyCrate",new Vector3(8,0,9),new Vector3(4,2.5f,3),chestWoodMat);
        }
        else if(kind==2) // drive-through garage with a large clear service bay
        {
            foreach(float x in new[]{-10f,10f})TravelGroundBox(root,"Garage_SideWall",new Vector3(x,0,0),new Vector3(1,5.5f,19),wallTanMat);
            GrayBox(root,"Garage_Roof",new Vector3(0,5.7f,0),new Vector3(22,.5f,21),roofRedMat);
            TravelGroundBox(root,"Garage_Workbench",new Vector3(-8,0,0),new Vector3(2,1.4f,8),chestWoodMat);
            TravelGroundBox(root,"Garage_ToolCabinet",new Vector3(8,0,-6),new Vector3(2,2.6f,3),roofBlueMat);
        }
        else if(kind==3) // ruined checkpoint, two staggered full-height walls
        {
            foreach(float z in new[]{-8f,8f})
            {
                TravelGroundBox(root,"Checkpoint_LongWall",new Vector3(z<0?-8:8,0,z),new Vector3(10,3.5f,1.4f),rockMat);
                TravelGroundBox(root,"Checkpoint_Pillar",new Vector3(z<0?-12:12,0,z),new Vector3(2,5,2),rockMat);
            }
            TravelGroundBox(root,"Checkpoint_Supplies",new Vector3(-10,0,0),new Vector3(3,2,4),chestWoodMat);
        }
        else // watch station: walkable ramp to a small raised lookout
        {
            GrayBox(root,"Watch_Deck",new Vector3(0,4,0),new Vector3(8,.4f,8),trunkMat);
            foreach(float x in new[]{-3.5f,3.5f})foreach(float z in new[]{-3.5f,3.5f})
                TravelGroundBox(root,"Watch_Support",new Vector3(x,0,z),new Vector3(.6f,4,.6f),trunkMat);
            GrayBox(root,"Watch_Roof",new Vector3(0,7.7f,0),new Vector3(9,.4f,9),roofGreenMat);
            foreach(float x in new[]{-3.5f,3.5f})GrayBox(root,"Watch_UpperPost",new Vector3(x,6,3.5f),new Vector3(.4f,4,.4f),trunkMat);
            Vector3 start=root.TransformPoint(new Vector3(0,0,-14));float floor=GetWorldHeight(start.x,start.z)-root.position.y;
            TacticRamp(root,"Watch_AccessRamp",new Vector3(0,floor,-14),new Vector3(0,4.24f,-3.95f),3.5f,trunkMat);
            GrayBox(root,"Watch_CoverRail",new Vector3(0,4.8f,3.8f),new Vector3(8,1.2f,.4f),trunkMat);
        }
    }
}
