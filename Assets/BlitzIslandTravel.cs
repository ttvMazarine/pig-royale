using UnityEngine;

public partial class BlitzIslandGenerator
{
    // Broad, walkable folds interrupt eye-level shots without filling the countryside with obstacles.
    // Heights use prop units; horizontal wavelengths stay in world metres as the island scale changes.
    private float CountrysideRelief(float x, float z)
    {
        float wx = x * mapScale, wz = z * mapScale;
        return 7f + 7f * Mathf.Sin(wx / 23f + Mathf.Sin(wz / 61f)) * Mathf.Cos(wz / 34f)
            + 4f * Mathf.Sin((wx + wz) / 43f)
            + 12f * (1f + Mathf.Sin(wx / 72f + .6f * Mathf.Cos(wz / 95f))) * .5f;
    }

    private float GetNaturalTravelTerrain(float x, float z)
    {
        float h = GetBaseTerrainHeight(x, z, out float river, out float coast);
        if (coast < 0) return h;
        return ApplyIronhogTerrain(x,z,ApplyOldTownTerrain(x, z, ApplyUndertideTerrain(x, z, ApplyMudFarmTerrain(x, z,
            ApplyBoroughTerrain(x, z, ApplyHogwreckTerrain(x, z,
            ApplyFrostTerrain(x, z, CarveRiverChannel(h, river / K), coast)))))));
    }

    private void InitializeTravelNetwork()
    {
        EnsureIslandShape();
        // Endpoints join district streets, the existing mountain trail, shoreline lifts and arena gates.
        AddRoad(3, new Vector2(20,105), new Vector2(20,160), new Vector2(-60,200), new Vector2(-180,155));
        AddRoad(3, new Vector2(20,160), new Vector2(125,200), new Vector2(230,205), new Vector2(320,240), new Vector2(335,280));
        AddRoad(3, new Vector2(175,-35), new Vector2(220,-35), new Vector2(253,30));
        AddRoad(3, new Vector2(20,-180), new Vector2(40,-230), new Vector2(140,-240), new Vector2(226,-300));
        AddRoad(3, new Vector2(320,-229), new Vector2(360,-110), new Vector2(400,0), new Vector2(350,130), new Vector2(320,240));
        AddRoad(3, new Vector2(20,-180), new Vector2(-75,-225), new Vector2(-120,-300), new Vector2(-300,-310), new Vector2(-300,-350));
        AddRoad(3, new Vector2(-150,-35), new Vector2(-173,-55));
        AddRoad(3, new Vector2(-180,155), new Vector2(-300,180), new Vector2(-345,95), new Vector2(-310,25));
        // Longer flank routes bend around the direct crossings. Cover is denser along these two loops.
        AddRoad(3, new Vector2(40,-230), new Vector2(15,-285), new Vector2(85,-340), new Vector2(160,-355), new Vector2(226,-300));
        AddRoad(3, new Vector2(20,160), new Vector2(65,215), new Vector2(145,222), new Vector2(195,215), new Vector2(230,205));
        // Western shoreline connects the Undertide exit to Old Town without crossing the sunken city.
        AddRoad(3, new Vector2(-345,95), new Vector2(-470,20), new Vector2(-490,-170), new Vector2(-475,-280), new Vector2(-420,-335));
        BuildRoadDistanceGrid();
        BuildRoadGrades();
        BuildRoadDistanceGrid(); // bridge runs have been straightened to match their decks
    }

    private bool IsTravelCountryside(Vector2 p, float margin)
    {
        float m = margin / mapScale;
        if(p.y> -145&&p.y<300&&Mathf.Abs((p.x-IronhogShoreX(p.y)-86)*mapScale)<75+margin)return false;
        if (GetCoastSignedDistance(p.x,p.y) < 20 + m) return false;
        if (FrostWeight(p.x,p.y) > .08f || FarmHeadlandWeight(p.x,p.y) > .01f) return false;
        if (Mathf.Abs(p.x-BoroughCenter.x)*mapScale < 160+margin && Mathf.Abs(p.y-BoroughCenter.y)*mapScale < 150+margin) return false;
        if (Vector2.Distance(p,HogwreckCenter)*mapScale < 155+margin) return false;
        if (Vector2.Distance(p,lakeCenter)*mapScale < 153+margin) return false;
        if (Vector2.Distance(p,pondCenter) < POND_RADIUS+20+m || OldTownExtent(p.x,p.y) < 1.45f) return false;
        foreach (Vector2 home in OldTownHomeSites) if (Vector2.Distance(p,home)*mapScale < 30+margin) return false;
        return true;
    }

    private Transform TravelRoot(Transform parent, string name, Vector2 p, float yaw)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(parent,false);
        root.position = new Vector3(p.x*mapScale,GetWorldHeight(p.x*mapScale,p.y*mapScale),p.y*mapScale);
        root.localRotation = Quaternion.Euler(0,yaw,0);
        return root;
    }

    private bool TravelSiteClear(Vector2 p, float radius)
    {
        if (!IsTravelCountryside(p,radius)) return false;
        if (GetDistanceToRoadNetwork(p,out _) * mapScale < radius+4) return false;
        float h = GetWorldHeight(p.x*mapScale,p.y*mapScale);
        if (h < 2 || GetWaterDepth(p.x*mapScale,p.y*mapScale)>.05f || riverGrid.Distance(p,out _)*mapScale<radius+10) return false;
        if(IsInsideAnyBuildingFootprint(p,(radius+5)/mapScale))return false;
        foreach(Vector3 occupied in countryOccupied)
            if(Vector2.Distance(p*mapScale,new Vector2(occupied.x,occupied.z))<radius+occupied.y+3)return false;
        for (int i=0;i<8;i++)
        {
            float angle=i*Mathf.PI/4;
            Vector2 q=p+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius/mapScale;
            if (Mathf.Abs(GetWorldHeight(q.x*mapScale,q.y*mapScale)-h)>(radius>=15?2.2f:radius*.25f)) return false;
        }
        return true;
    }

    private void BuildTravelEncounters()
    {
        Transform root=new GameObject("CountrysideTravel").transform;root.SetParent(mapRoot,false);
        countryOccupied.Clear();
        int groups=0,stops=0;
        for (int r=0;r<roadPolylines.Count;r++)
        {
            Vector2[] route=roadPolylines[r];
            float distance=0,nextCover=18,nextStop=80;
            for (int i=1;i<route.Length-1;i++)
            {
                distance+=Vector2.Distance(route[i-1],route[i])*mapScale;
                Vector2 forward=(route[i+1]-route[i-1]).normalized;
                Vector2 side=new Vector2(forward.y,-forward.x);
                float yaw=Mathf.Atan2(forward.x,forward.y)*Mathf.Rad2Deg;
                if(distance>=nextCover)
                {
                    // Alternating islands of hard cover, with 20-50m gaps and a clear central road.
                    Vector2 p=route[i]+side*((groups%2==0?1:-1)*19f/mapScale);
                    nextCover=distance+(r==8||r==9?28:55);
                    if(TravelSiteClear(p,9))
                    {
                        Transform group=TravelRoot(root,"TravelCover_"+groups,p,yaw);
                        group.gameObject.AddComponent<PigCoverProp>().type=PigCoverProp.PropType.StoneWall;
                        foreach(float z in new[]{-5f,5f})
                            TravelGroundBox(group,"Travel_StoneCover",new Vector3(-2,0,z),new Vector3(1.5f,3.3f,6),rockMat);
                        TravelGroundBox(group,"Travel_BrokenWall",new Vector3(1,0,-8),new Vector3(7,2.7f,1.2f),wallBrickMat);
                        countryOccupied.Add(new Vector3(group.position.x,9,group.position.z));
                        groups++;
                    }
                }
                if(distance<nextStop)continue;
                nextStop=distance+35;
                // Search both shoulders, keeping the whole stop off the roadway and existing districts.
                for(int s=0;s<6;s++)
                {
                    Vector2 p=route[i]+side*((s%2==0?1:-1)*(29f+s/2*12f)/mapScale);
                    if(!TravelSiteClear(p,16))continue;
                    Transform stop=TravelRoot(root,"RoadsideStop_"+stops,p,yaw);
                    BuildCountryStop(stop,stops%5);
                    BuildCountryApproach(stop,route[i]);
                    countryOccupied.Add(new Vector3(stop.position.x,16,stop.position.z));
                    nextStop=distance+110;
                    stops++;break;
                }
            }
        }
        BuildCountrysideLandscape(root);
        Debug.Log($"[Travel] {roadPolylines.Count} connected routes, {bridgeSpans.Count} bridges, {groups} spaced hard-cover groups, {stops} unnamed roadside stops; direct lanes and two covered flank loops.");
    }

    // Sink individual walls into the sampled ground rather than leaving props floating on slopes.
    private void TravelGroundBox(Transform root,string name,Vector3 offset,Vector3 size,Material mat)
    {
        Vector3 w=root.TransformPoint(offset);
        float ground=GetWorldHeight(w.x,w.z),lowest=ground;
        foreach(float x in new[]{-.5f,0f,.5f})foreach(float z in new[]{-.5f,0f,.5f})
        {
            Vector3 corner=root.TransformPoint(offset+new Vector3(x*size.x,0,z*size.z));
            lowest=Mathf.Min(lowest,GetWorldHeight(corner.x,corner.z));
        }
        // Extend the foundation down to the lowest corner, preserving the wall's intended top.
        float top=ground+size.y-.15f,bottom=lowest-.25f;
        size.y=top-bottom;
        offset.y=(top+bottom)*.5f-root.position.y;
        GrayBox(root,name,offset,size,mat);
    }

    private void BuildTravelStop(Transform root,int kind)
    {
        root.gameObject.AddComponent<PigCoverProp>().type=PigCoverProp.PropType.Ruin;
        if(kind==0) // roofless farmhouse: two broken corners, with wide exits on both sides
        {
            TravelGroundBox(root,"Farmhouse_RuinedBack",new Vector3(0,0,-4),new Vector3(11,3.5f,.7f),wallBrickMat);
            TravelGroundBox(root,"Farmhouse_WestWall",new Vector3(-5,0,0),new Vector3(.7f,3.2f,8),wallBrickMat);
            TravelGroundBox(root,"Farmhouse_BrokenEast",new Vector3(5,0,-2),new Vector3(.7f,2,4),wallBrickMat);
            TravelGroundBox(root,"Farmhouse_Hearth",new Vector3(2,0,-3),new Vector3(2,4,1.7f),rockMat);
        }
        else if(kind==1) // open campsite; shelters flank a clear central exit
        {
            foreach(float x in new[]{-4f,4f})
            {
                TravelGroundBox(root,"Camp_Log",new Vector3(x,0,0),new Vector3(1.2f,1.4f,6),trunkMat);
                GrayBox(root,"Camp_Canvas",new Vector3(x,2,-1),new Vector3(4,.25f,5),roofGreenMat);
                TravelGroundBox(root,"Camp_Supplies",new Vector3(x,0,-2),new Vector3(2,2,2),chestWoodMat);
            }
        }
        else if(kind==2) // roadside shop: open front and rear entrance
        {
            foreach(float x in new[]{-4f,4f})TravelGroundBox(root,"Shop_SideWall",new Vector3(x,0,0),new Vector3(.6f,3.5f,7),wallTanMat);
            GrayBox(root,"Shop_Roof",new Vector3(0,3.6f,0),new Vector3(9,.35f,8),roofRedMat);
            TravelGroundBox(root,"Shop_Counter",new Vector3(-2,0,3),new Vector3(3,1.5f,1.2f),chestWoodMat);
            TravelGroundBox(root,"Shop_Stock",new Vector3(2.5f,0,-2),new Vector3(2,2,2),chestWoodMat);
        }
        else if(kind==3) // open quarry ruins, not disconnected pretend cave mouths
        {
            TravelGroundBox(root,"Quarry_BrokenWestWall",new Vector3(-4,0,0),new Vector3(1.1f,3.4f,8),rockMat);
            TravelGroundBox(root,"Quarry_BrokenEastWall",new Vector3(4,0,-2),new Vector3(1.1f,2.2f,4),rockMat);
            TravelGroundBox(root,"Quarry_StoneStack",new Vector3(3,0,3),new Vector3(2.4f,1.5f,2),rockMat);
        }
        else
        {
            TravelGroundBox(root,"Wagon_AbandonedBody",Vector3.zero,new Vector3(3.6f,2.3f,7),chestWoodMat);
            foreach(float x in new[]{-2f,2f})foreach(float z in new[]{-2f,2f})
                TravelGroundBox(root,"Wagon_Wheel",new Vector3(x,0,z),new Vector3(.45f,1.6f,1.6f),trunkDarkMat);
            TravelGroundBox(root,"Wagon_FallenCargo",new Vector3(5,0,2),new Vector3(2,1.8f,2),chestWoodMat);
        }
    }
}
