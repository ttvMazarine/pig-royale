using UnityEngine;
using System.Collections.Generic;

// Remake stage 2. Later districts are deliberately absent until the player approves this one.
public partial class BlitzIslandGenerator
{
    private static readonly Vector2 FrostCenter = new Vector2(-180f, 365f);
    private Material frostSnowMat, frostIceMat, frostStoneMat, frostWoodMat, frostRoofMat, frostPineMat;
    private Mesh frostConeMesh;
    // Coordinates are map units; heights retain the existing propScale convention.
    private static readonly Vector3[] FrostPads = {
        new Vector3(-180, 78, 320), // main lodge
        new Vector3(-220, 78, 300), new Vector3(-135, 78, 305),
        new Vector3(-220, 78, 345), new Vector3(-130, 78, 350),
        new Vector3(-175, 205, 470) // summit refuge
    };
    private static readonly Vector3[][] FrostTrails = {
        new [] { new Vector3(-180,16,155), new Vector3(-190,38,215), new Vector3(-180,78,280), new Vector3(-180,78,350),
            new Vector3(-260,108,370), new Vector3(-275,142,420), new Vector3(-230,175,460), new Vector3(-175,205,470) },
        new [] { new Vector3(0,16,245), new Vector3(-60,38,270), new Vector3(-125,78,320), new Vector3(-180,78,320) },
        new [] { new Vector3(-385,16,275), new Vector3(-315,38,290), new Vector3(-250,78,320), new Vector3(-180,78,320) },
        // Terrace flanks and a rising rock-cut shortcut through the switchback.
        new [] { new Vector3(-180,78,280), new Vector3(-207,78,290), new Vector3(-207,78,336), new Vector3(-180,78,350) },
        new [] { new Vector3(-180,78,280), new Vector3(-153,78,290), new Vector3(-153,78,336), new Vector3(-180,78,350) },
        new [] { new Vector3(-260,108,370), new Vector3(-245,145,410), new Vector3(-230,175,460) }
    };

    private float FrostWeight(float x, float z)
    {
        float dx = (x - FrostCenter.x) / 245f, dz = (z - FrostCenter.y) / 215f;
        return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Mathf.Sqrt(dx * dx + dz * dz) - 0.66f) / 0.34f));
    }
    // Snow biome outline (map units): the whole north-west of the island, from the west coast to the central meridian.
    // Only the ground cover follows this outline; the mountain terrain keeps using FrostWeight.
    private static readonly Vector2[] FrostSnowOutline = {
        new Vector2(-720,350), new Vector2(-680,440), new Vector2(-560,500), new Vector2(-364,514), new Vector2(-198,550),
        new Vector2(-47,555), new Vector2(-5,514), new Vector2(16,385), new Vector2(36,262), new Vector2(-33,221),
        new Vector2(-157,180), new Vector2(-281,174), new Vector2(-378,198), new Vector2(-447,221), new Vector2(-544,265),
        new Vector2(-640,295), new Vector2(-720,300)
    };
    private static readonly Vector2 FrostSnowMin = new Vector2(-730, 165), FrostSnowMax = new Vector2(45, 565);
    private float FrostSnowSignedDistance(float x, float z)
    {
        Vector2 p = new Vector2(x, z);
        bool inside = false; float best = float.MaxValue;
        for (int i = 0, j = FrostSnowOutline.Length - 1; i < FrostSnowOutline.Length; j = i++)
        {
            Vector2 a = FrostSnowOutline[j], b = FrostSnowOutline[i];
            if ((b.y > z) != (a.y > z) && x < (a.x - b.x) * (z - b.y) / (a.y - b.y) + b.x) inside = !inside;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / (b - a).sqrMagnitude);
            best = Mathf.Min(best, Vector2.Distance(p, Vector2.Lerp(a, b, t)));
        }
        return inside ? best : -best;
    }
    private bool IsFrostSnow(float x, float z)
    {
        if (GetCoastSignedDistance(x,z) <= 12f) return false;
        if (FrostWeight(x,z) > 0.18f) return true;
        // Ragged edge so the biome border reads as natural snowfall rather than a polygon.
        float edgeNoise = (Mathf.PerlinNoise(x * 0.02f + 31f, z * 0.02f + 57f) - 0.5f) * 36f;
        return FrostSnowSignedDistance(x,z) + edgeNoise > 0f;
    }

    private float FrostTrailDistance(Vector2 p, out float height)
    {
        float best = float.MaxValue; height = 0;
        foreach (Vector3[] trail in FrostTrails)
            for (int i=1; i<trail.Length; i++)
            {
                Vector2 a = new Vector2(trail[i-1].x, trail[i-1].z), b = new Vector2(trail[i].x, trail[i].z);
                float t = Mathf.Clamp01(Vector2.Dot(p-a,b-a)/(b-a).sqrMagnitude);
                float d = Vector2.Distance(p, Vector2.Lerp(a,b,t));
                if (d < best) { best=d; height=Mathf.Lerp(trail[i-1].y,trail[i].y,t); }
            }
        return best;
    }
    private float ApplyFrostTerrain(float x, float z, float original, float coast)
    {
        float weight = FrostWeight(x,z) * Mathf.SmoothStep(0,1,Mathf.Clamp01((coast-12f)/45f));
        if (weight <= 0) return original;
        Vector2 p = new Vector2(x,z);
        float Peak(float cx,float cz,float height,float radius)
        {
            float d = Vector2.Distance(p,new Vector2(cx,cz))/radius;
            return height * Mathf.Pow(Mathf.Max(0,1-d),1.35f);
        }
        float mountain = 48f + Mathf.Max(Peak(-290,435,245,135),Peak(-145,485,290,135),Peak(-55,390,225,115));
        mountain += (Mathf.PerlinNoise(x*0.035f+100,z*0.035f+100)-0.5f)*15f;
        float trailDistance = FrostTrailDistance(p,out float trailHeight);
        mountain = Mathf.Lerp(mountain,trailHeight,1f-Mathf.SmoothStep(0,1,Mathf.Clamp01((trailDistance-9f)/20f)));
        for (int i=0;i<FrostPads.Length;i++)
        {
            Vector3 pad=FrostPads[i];
            float distance=Vector2.Distance(p,new Vector2(pad.x,pad.z));
            float radius=i==0 ? 22f : 15f;
            mountain=Mathf.Lerp(mountain,pad.y,1f-Mathf.SmoothStep(0,1,Mathf.Clamp01((distance-radius)/14f)));
        }
        return Mathf.Lerp(original,mountain,weight);
    }

    private void CreateFrostMaterials()
    {
        frostSnowMat=CreateMat(new Color(0.85f,0.93f,1f),0.15f);
        frostIceMat=CreateMat(new Color(0.30f,0.72f,0.89f),0.45f);
        frostStoneMat=CreateMat(new Color(0.25f,0.33f,0.43f),0.12f);
        frostWoodMat=CreateMat(new Color(0.28f,0.14f,0.095f),0.15f);
        frostRoofMat=CreateMat(new Color(0.91f,0.96f,1f),0.1f);
        frostPineMat=CreateMat(new Color(0.07f,0.22f,0.23f),0.15f);
    }

    private void BuildFrostPeaks()
    {
        for(int i=0;i<FrostPads.Length;i++)
        {
            Vector3 p=FrostPads[i];
            bool lodge=i==0;
            CreateFortniteHouse(new Vector2(p.x,p.z),lodge?new Vector2(27,22):i==5?new Vector2(14,18):new Vector2(14+i%3*2,14+i%2*3),
                7f, i==5?180f:0f, frostWoodMat,frostRoofMat,
                lodge?"FrostPeaks_SnowfallLodge":i==5?"FrostPeaks_SummitRefuge":"FrostPeaks_Chalet_"+i,
                hasPorch:true,hasChimney:true,stories:lodge?2:1,maxChests:lodge?3:1);
        }
        Transform decor = new GameObject("FrostPeaks_AlpineScenery").transform;
        decor.SetParent(mapRoot,false);
        // Snow-covered pines form small groves. Keep entrances, terraces and approach trails clear.
        for(int i=0;i<640;i++)
        {
            Vector2 p=new Vector2(Random.Range(FrostSnowMin.x,FrostSnowMax.x),Random.Range(FrostSnowMin.y,FrostSnowMax.y));
            if(!IsFrostSnow(p.x,p.y) || FrostTrailDistance(p,out _) < 14f || FrostNearPad(p,32f)) continue;
            float y=GetWorldHeight(p.x*mapScale,p.y*mapScale);
            float rise=Mathf.Abs(GetWorldHeight((p.x+4)*mapScale,p.y*mapScale)-y);
            if(rise>3.5f || y>90f) continue;
            FrostPine(decor,new Vector3(p.x*mapScale,y,p.y*mapScale),Random.Range(5f,10f));
            treePositionsUnscaled.Add(p);
        }
        // Low rocks provide cover along routes; tall ice formations identify the summit skyline.
        for(int i=0;i<190;i++)
        {
            Vector2 p=new Vector2(Random.Range(FrostSnowMin.x,FrostSnowMax.x),Random.Range(FrostSnowMin.y,FrostSnowMax.y));
            if(!IsFrostSnow(p.x,p.y)||FrostNearPad(p,30f)||FrostTrailDistance(p,out _) < 12f) continue;
            Vector3 at=new Vector3(p.x*mapScale,GetWorldHeight(p.x*mapScale,p.y*mapScale),p.y*mapScale);
            float size=Random.Range(1.4f,3.6f);
            GameObject rock=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            rock.name="FrostPeaks_SnowBoulder";rock.transform.SetParent(decor,false);
            rock.transform.localPosition=at+Vector3.up*size*0.3f;
            rock.transform.localScale=new Vector3(size*1.8f,size,size*1.3f);
            rock.GetComponent<Renderer>().sharedMaterial=i%3==0?frostSnowMat:frostStoneMat;
            rocksPlaced++;
        }
        // Ice pillars are solid, readable silhouettes; spaced away from the walking route.
        foreach(Vector2 p in new[]{new Vector2(-85,420),new Vector2(-75,438),new Vector2(-99,447),new Vector2(-307,447)})
        {
            float y=GetWorldHeight(p.x*mapScale,p.y*mapScale);
            GameObject ice=CreateBox(decor,"FrostPeaks_IceSpire",new Vector3(p.x*mapScale,y+7,p.y*mapScale),new Vector3(3,17,4),frostIceMat);
            ice.transform.localRotation=Quaternion.Euler(8,25,-12);
        }
        // Route markers also make the walkable switchback visible from a distance.
        foreach(Vector3[] trail in FrostTrails)
            for(int i=1;i<trail.Length;i++)
            {
                Vector3 a=trail[i-1],b=trail[i];
                int steps=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(a,b)/24f));
                for(int j=0;j<steps;j++)
                {
                    Vector3 p=Vector3.Lerp(a,b,(float)j/steps);
                    float x=(p.x+8f)*mapScale,z=p.z*mapScale,y=GetWorldHeight(x,z);
                    CreateBox(decor,"FrostPeaks_TrailPost",new Vector3(x,y+1.2f,z),new Vector3(0.18f,2.4f,0.18f),frostWoodMat);
                    CreateBox(decor,"FrostPeaks_TrailFlag",new Vector3(x+0.5f,y+2.15f,z),new Vector3(1f,0.5f,0.08f),frostIceMat);
                }
            }
        // Outdoor loot on the village terrace, accessible without climbing a sheer peak.
        foreach(Vector2 p in new[]{new Vector2(-180,287),new Vector2(-246,320),new Vector2(-111,320),new Vector2(-247,410)})
        {
            float x=p.x*mapScale,z=p.y*mapScale;
            CreateLootChest(mapRoot,new Vector3(x,GetWorldHeight(x,z)+0.12f,z));
            poiOutdoorChestCount++;
        }
        BuildFrostFightingRoutes(decor);
        Debug.Log("[FrostPeaks] Six alpine buildings, sheltered switchbacks, two lodge flanks and a rising cave shortcut.");
    }
    private static bool FrostNearPad(Vector2 p,float margin)
    {
        foreach(Vector3 pad in FrostPads) if(Vector2.Distance(p,new Vector2(pad.x,pad.z))<margin) return true;
        return false;
    }
    private void FrostPine(Transform parent,Vector3 at,float height)
    {
        CreateBox(parent,"FrostPeaks_PineTrunk",at+Vector3.up*height*0.3f,new Vector3(0.45f,height*0.6f,0.45f),frostWoodMat);
        if(frostConeMesh==null)
        {
            var vertices=new List<Vector3>();var triangles=new List<int>();
            for(int i=0;i<8;i++)
            {
                float a=i*Mathf.PI/4,b=(i+1)*Mathf.PI/4;int n=vertices.Count;
                vertices.Add(new Vector3(Mathf.Cos(a),0,Mathf.Sin(a)));vertices.Add(Vector3.up);
                vertices.Add(new Vector3(Mathf.Cos(b),0,Mathf.Sin(b)));
                triangles.Add(n);triangles.Add(n+1);triangles.Add(n+2);
            }
            frostConeMesh=new Mesh();frostConeMesh.SetVertices(vertices);frostConeMesh.SetTriangles(triangles,0);frostConeMesh.RecalculateNormals();
        }
        for(int tier=0;tier<3;tier++)
        {
            float radius=height*(0.29f-tier*0.065f);
            GameObject crown=new GameObject("FrostPeaks_SnowPine");crown.transform.SetParent(parent,false);
            crown.transform.localPosition=at+Vector3.up*height*(0.22f+tier*0.21f);
            crown.transform.localScale=new Vector3(radius,height*0.40f,radius);
            crown.AddComponent<MeshFilter>().sharedMesh=frostConeMesh;crown.AddComponent<MeshRenderer>().sharedMaterial=tier==1?frostPineMat:frostSnowMat;
        }
    }
}
