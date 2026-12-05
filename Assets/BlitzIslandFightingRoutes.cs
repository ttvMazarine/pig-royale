using UnityEngine;
using System.Collections.Generic;

public partial class BlitzIslandGenerator
{
    private void BuildFrostFightingRoutes(Transform decor)
    {
        // Windbreak shelters overlook the exposed trail, keeping a wide passage under each roof.
        foreach(Vector2 p in new[]{new Vector2(-190,220),new Vector2(-245,370),new Vector2(-270,420),new Vector2(-220,454)})
        {
            // Do not leave separate shelter roofs intersecting the cave's continuous banks.
            Vector3[] caveTrail=FrostTrails[FrostTrails.Length-1];
            bool nearCave=false;
            for(int i=1;i<caveTrail.Length;i++)
            {
                Vector2 a=new Vector2(caveTrail[i-1].x,caveTrail[i-1].z),b=new Vector2(caveTrail[i].x,caveTrail[i].z);
                float t=Mathf.Clamp01(Vector2.Dot(p-a,b-a)/(b-a).sqrMagnitude);
                if(Vector2.Distance(p,Vector2.Lerp(a,b,t))*mapScale<22)nearCave=true;
            }
            if(nearCave)continue;
            Vector3 at=new Vector3(p.x*mapScale,GetWorldHeight(p.x*mapScale,p.y*mapScale),p.y*mapScale);
            Transform shelter=TacticRoot(decor,"Frost_SwitchbackShelter",at);
            GrayBox(shelter,"Frost_ShelterRoof",new Vector3(0,4.5f,0),new Vector3(10,.5f,8),frostStoneMat);
            foreach(float x in new[]{-4.5f,4.5f})GrayBox(shelter,"Frost_ShelterWing",new Vector3(x,2,0),new Vector3(.8f,4,8),frostStoneMat);
            // Half-height end cover leaves two exits, neither reduced to a single doorway.
            GrayBox(shelter,"Frost_Windbreak",new Vector3(0,1,-3.5f),new Vector3(4,2,.7f),frostSnowMat);
        }
        // The heightfield cuts the shortcut floor; a continuous stone vault supplies a genuine overhead cave.
        Vector3[] shortcut=FrostTrails[FrostTrails.Length-1];
        var points=new List<Vector3>();
        for(int i=0;i<shortcut.Length-1;i++)
        {
            int steps=Mathf.CeilToInt(Vector3.Distance(shortcut[i],shortcut[i+1])*mapScale/2f);
            for(int k=0;k<steps;k++)
            {
                Vector3 p=Vector3.Lerp(shortcut[i],shortcut[i+1],k/(float)steps);
                float x=p.x*mapScale,z=p.z*mapScale;
                points.Add(new Vector3(x,GetWorldHeight(x,z),z));
            }
        }
        Vector3 end=shortcut[shortcut.Length-1];
        points.Add(new Vector3(end.x*mapScale,GetWorldHeight(end.x*mapScale,end.z*mapScale),end.z*mapScale));
        BuildFrostCaveVault(decor,points);
        foreach(float side in new[]{-1f,1f})
        {
            Vector2 p=new Vector2(-180+side*27,320);
            float x=p.x*mapScale,z=p.y*mapScale,y=GetWorldHeight(x,z);
            Transform wall=TacticRoot(decor,"Frost_LodgeFlankCover",new Vector3(x,y,z));
            GrayBox(wall,"Frost_LodgeSnowWall",new Vector3(side*3,1.1f,0),new Vector3(1.2f,2.2f,11),frostStoneMat);
        }
    }

    private void BuildFrostCaveVault(Transform decor,List<Vector3> points)
    {
        var stone=new List<Vector3>();var rockFaces=new List<int>();
        var snow=new List<Vector3>();var snowFaces=new List<int>();
        void Quad(List<Vector3> v,List<int> t,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
        {
            int n=v.Count;v.AddRange(new[]{a,b,c,d,a,b,c,d});
            t.AddRange(new[]{n,n+1,n+2,n,n+2,n+3,n+4,n+6,n+5,n+4,n+7,n+6});
        }
        // A single shared cross-section at every station prevents cracks at bends.
        // The central chamber widens smoothly; both mouths reach the connected trail junctions.
        float Radius(int i) => 3.2f+2.3f*Mathf.Pow(Mathf.Sin(i*Mathf.PI/(points.Count-1)),4);
        Vector3 Right(int i)
        {
            Vector3 d=points[Mathf.Min(points.Count-1,i+1)]-points[Mathf.Max(0,i-1)];
            return new Vector3(d.z,0,-d.x).normalized;
        }
        Vector3 Cross(int i,float angle,float shell)
        {
            // Gentle irregular facets read as rock while preserving a generous walking envelope.
            float rough=.22f*Mathf.Sin(i*.43f+angle*5)+.14f*Mathf.Sin(i*.71f-angle*3);
            float radius=Radius(i)+shell+rough;
            return points[i]+Right(i)*(Mathf.Cos(angle)*radius)+Vector3.up*(2.7f+Mathf.Sin(angle)*radius*.8f);
        }
        Vector3 Foot(int i,float side)
        {
            Vector3 p=points[i]+Right(i)*side*(Radius(i)+10f);
            p.y=GetWorldHeight(p.x,p.z)-.15f;
            return p;
        }
        for(int i=0;i<points.Count-1;i++)
        {
            for(int j=0;j<12;j++)
            {
                float a=j*Mathf.PI/12,b=(j+1)*Mathf.PI/12;
                Quad(stone,rockFaces,Cross(i,a,0),Cross(i+1,a,0),Cross(i+1,b,0),Cross(i,b,0));
                Quad(snow,snowFaces,Cross(i,a,2),Cross(i,b,2),Cross(i+1,b,2),Cross(i+1,a,2));
                // Only the stone rim is capped: the actual entrance stays open.
                if(i==0||i==points.Count-2)
                {
                    int e=i==0?i:i+1;
                    Quad(stone,rockFaces,Cross(e,a,0),Cross(e,b,0),Cross(e,b,2),Cross(e,a,2));
                }
            }
            foreach(float angle in new[]{0f,Mathf.PI})
            {
                float side=angle==0?1:-1;
                Vector3 a=Cross(i,angle,0),b=Cross(i+1,angle,0);
                Quad(stone,rockFaces,a,b,b-Vector3.up*3.2f,a-Vector3.up*3.2f);
                // Continuous banks replace the detached spherical rocks along the old tunnel.
                Quad(snow,snowFaces,Cross(i,angle,2),Foot(i,side),Foot(i+1,side),Cross(i+1,angle,2));
                if(i==0||i==points.Count-2)
                {
                    int e=i==0?i:i+1;
                    Vector3 inner=Cross(e,angle,0);
                    Quad(stone,rockFaces,inner,inner-Vector3.up*3.2f,Foot(e,side),Cross(e,angle,2));
                }
            }
        }
        HogMesh(decor,"Frost_CaveShortcutVault",stone,rockFaces,frostStoneMat,true);
        HogMesh(decor,"Frost_CaveSnowCap",snow,snowFaces,frostSnowMat,true);
        for(int i=4;i<points.Count-4;i+=8)
        {
            // Small wall-mounted ice markers leave the full floor and head clearance free.
            Vector3 p=points[i]+Right(i)*(Radius(i)-.15f)+Vector3.up*2.6f;
            GrayBox(decor,"Frost_CaveIceMarker",p,new Vector3(.25f,.65f,.3f),frostIceMat,false);
        }
    }

    private void BuildHogwreckFightingRoutes(Transform root)
    {
        // A raised, continuous spectator circuit passes ABOVE the four driving gates.
        HogRing(root,"Hogwreck_SpectatorConcourse",.95f,1,82,62,9,9,hogConcrete,true);
        for(int i=0;i<64;i++)
        {
            // Gaps align with all four access ramps; the ring remains continuous underfoot.
            if(i%16==7||i%16==8)continue;
            float a=(i+.5f)*Mathf.PI*2/64;
            Vector3 tangent=new Vector3(-82*Mathf.Sin(a),0,62*Mathf.Cos(a));
            var rail=GrayBox(root,"Hogwreck_ConcourseOuterCover",new Vector3(Mathf.Cos(a)*82,9.6f,Mathf.Sin(a)*62),new Vector3(.3f,1.2f,tangent.magnitude*Mathf.PI*2/64+.1f),hogOrange);
            rail.transform.localRotation=Quaternion.LookRotation(tangent);
        }
        for(int i=0;i<4;i++)
        {
            float a=(45+i*90)*Mathf.Deg2Rad;
            Vector3 bottom=new Vector3(Mathf.Cos(a)*111,.12f,Mathf.Sin(a)*87);
            Vector3 top=new Vector3(Mathf.Cos(a)*79.5f,9,Mathf.Sin(a)*60.2f);
            TacticRamp(root,"Hogwreck_SpectatorAccess_"+i,bottom,top,4.2f,hogConcrete);
        }
        // Recessed service bays shelter infantry outside the oval and retain both side exits.
        foreach(float side in new[]{-1f,1f})
        {
            Transform bay=TacticRoot(root,"Hogwreck_CoveredPitLane",new Vector3(side*34,0,-71));
            GrayBox(bay,"PitLane_ExtendedRoof",new Vector3(0,4.4f,0),new Vector3(27,.35f,13),hogSteel);
            GrayBox(bay,"PitLane_ServiceDivider",new Vector3(side*6,1.4f,-1),new Vector3(.65f,2.8f,7),hogConcrete);
            HogTyres(bay,new Vector3(-side*8,0,3));
            GrayBox(bay,"PitLane_ToolChest",new Vector3(side*10,.8f,-3),new Vector3(3,1.6f,1.2f),hogOrange);
            HogText(bay,"PIT WALK — EXITS BOTH SIDES",new Vector3(0,3.2f,-6.6f),.6f,hogCream.color);
        }
    }

    private void BuildFarmFightingSpaces(Transform root,Transform barn,Material hay,Material wood,Material roof)
    {
        // The central wagon aisle remains open from one barn door to the other.
        foreach(float side in new[]{-1f,1f})
        {
            GrayBox(barn,"Barn_HayloftDeck",new Vector3(side*13,5.35f,8),new Vector3(10,.3f,26),wood);
            TacticRamp(barn,"Barn_HayloftRamp",new Vector3(side*13,.12f,-21),new Vector3(side*13,5.5f,-5),3.6f,wood);
            GrayBox(barn,"Barn_LoftInnerCover",new Vector3(side*8,6.05f,7),new Vector3(.25f,1.1f,17),wood);
            foreach(float z in new[]{3f,16f})GrayBox(barn,"Barn_LoftHayCover",new Vector3(side*14,6.25f,z),new Vector3(4,1.5f,3),hay);
        }
        GrayBox(barn,"Barn_LoftRearBridge",new Vector3(0,5.35f,19),new Vector3(16,.3f,4),wood);
        GrayBox(barn,"Barn_LoftRearRail",new Vector3(0,6.05f,21),new Vector3(16,1.1f,.25f),wood);
        // Solid hay islands alternate between rows. Five-metre cross lanes stay empty.
        foreach(float center in new[]{-53f,44f})foreach(float x in new[]{-15f,15f})
        {
            GrayBox(root,"Farm_FieldHayCover",new Vector3(center+x,1.15f,-66),new Vector3(4.5f,2.3f,3.2f),hay);
            GrayBox(root,"Farm_FieldSupplyCover",new Vector3(center-x,.9f,-78),new Vector3(3,1.8f,2.8f),wood);
        }
        // Open-sided shade shelters face the yard; the pen mouths at x=29, z=+-6 remain clear.
        foreach(float z in new[]{-12f,28f})
        {
            GrayBox(root,"Farm_PenShadeRoof",new Vector3(60,4,z),new Vector3(15,.3f,8),roof);
            foreach(float x in new[]{53f,67f})GrayBox(root,"Farm_PenShadePost",new Vector3(x,2,z+3.5f),new Vector3(.3f,4,.3f),wood);
            GrayBox(root,"Farm_PenHayIsland",new Vector3(59,1,z-2),new Vector3(4,2,2.5f),hay);
        }
        foreach(Vector2 field in new[]{new Vector2(385,472),new Vector2(510,275)})foreach(float dx in new[]{-15f,15f})
        {
            Vector2 p=field+new Vector2(dx,0);
            if(FarmHeadlandWeight(p.x,p.y)<.98f)continue;
            Vector3 w=new Vector3(p.x*mapScale,0,p.y*mapScale);w.y=GetWorldHeight(w.x,w.z)+1.2f;
            GrayBox(mapRoot,"Farm_HeadlandHayCover",w,new Vector3(5,2.4f,3.5f),hay);
        }
    }

    private void BuildBarnLoftNavigation(Transform barn)
    {
        var nav=new PigBuildingNav("MudFarm_ClassicBarn",barn,38,48,16,.12f,5.5f,2);
        int front=nav.AddNode(barn.TransformPoint(new Vector3(0,.15f,-28)),-1),back=nav.AddNode(barn.TransformPoint(new Vector3(0,.15f,28)),-1);
        nav.exits.Add(front);nav.exits.Add(back);
        int a=nav.AddNode(barn.TransformPoint(new Vector3(0,.15f,-15)),0),b=nav.AddNode(barn.TransformPoint(new Vector3(0,.15f,15)),0);
        nav.rooms.Add(a);nav.rooms.Add(b);nav.Link(front,a);nav.Link(a,b);nav.Link(b,back);
        foreach(float side in new[]{-1f,1f})
        {
            int foot=nav.AddNode(barn.TransformPoint(new Vector3(side*13,.15f,-22)),0);
            int top=nav.AddNode(barn.TransformPoint(new Vector3(side*13,5.55f,-4)),1);
            int loft=nav.AddNode(barn.TransformPoint(new Vector3(side*11,5.55f,10)),1);
            int rear=nav.AddNode(barn.TransformPoint(new Vector3(side*6,5.55f,19)),1);
            nav.Link(a,foot);nav.Link(foot,top);nav.Link(top,loft);nav.Link(loft,rear);nav.rooms.Add(loft);
        }
        buildingNavs.Add(nav);RegisterBespokeNavigation(barn,nav,38,48,2.6f,.15f,5.55f);
    }

    private void BuildCloudFightingSpaces(Transform root,Material marble,Material gold,PigBuildingNav nav)
    {
        foreach(float side in new[]{-1f,1f})
        {
            // Courtyard screens have central gaps, plus a broad passage along each side.
            foreach(float z in new[]{side*54,side*70})foreach(float x in new[]{-2f,26f})
                {
                    GrayBox(root,"Cloud_CourtyardScreen",new Vector3(x,1.25f,z),new Vector3(12,2.5f,.6f),marble);
                    GrayBox(root,"Cloud_CourtyardCoping",new Vector3(x,2.55f,z),new Vector3(12.2f,.12f,.7f),gold,false);
                }
            GrayBox(root,"Cloud_CourtyardWell",new Vector3(12,.7f,side*62),new Vector3(4,1.4f,4),gold);
            TacticArch(root,"Cloud_CourtyardArch",new Vector3(-8,0,side*62),90,5,2.8f,1.2f,marble);
            TacticArch(root,"Cloud_CourtyardArch",new Vector3(32,0,side*62),90,5,2.8f,1.2f,marble);
            Vector3[] path={new Vector3(-27,0,side*10),new Vector3(-27,0,side*48),new Vector3(-12,0,side*62),new Vector3(40,0,side*62),new Vector3(54,0,side*48),new Vector3(54,0,side*10)};
            for(int i=1;i<path.Length;i++)
            {
                Vector3 a=path[i-1],b=path[i],d=b-a;
                Transform gallery=TacticRoot(root,"Cloud_ShelteredGallery",(a+b)*.5f,Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg);
                GrayBox(gallery,"Cloud_GalleryRoof",new Vector3(0,4.5f,0),new Vector3(4.5f,.4f,d.magnitude+.5f),marble);
                foreach(float edge in new[]{-2.2f,2.2f})GrayBox(gallery,"Cloud_GalleryGoldenEdge",new Vector3(edge,4.75f,0),new Vector3(.2f,.2f,d.magnitude+.5f),gold,false);
                int bays=Mathf.CeilToInt(d.magnitude/8);
                for(int j=0;j<=bays;j++)
                {
                    float z=-d.magnitude*.5f+d.magnitude*j/bays;
                    GrayBox(gallery,"Cloud_GalleryPillar",new Vector3(-2.25f,2.1f,z),new Vector3(.5f,4.2f,.5f),gold);
                }
                // Short solid screens break long lateral shots but leave gaps to the open court.
                for(int j=0;j<bays;j+=2)
                    GrayBox(gallery,"Cloud_GalleryCover",new Vector3(-2.25f,1.15f,-d.magnitude*.5f+d.magnitude*(j+.5f)/bays),new Vector3(.5f,2.3f,4),marble);
            }
        }
        // Offset screens inside the main hall leave the original arrival and east-west axis open.
        foreach(float x in new[]{5f,27f})GrayBox(root,"Cloud_ShrineScreen",new Vector3(x,1.5f,16),new Vector3(5,3,.7f),marble);
        RegisterBespokeNavigation(root,nav,204,160,3.5f);
    }
}
