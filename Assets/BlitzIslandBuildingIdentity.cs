using UnityEngine;

public partial class BlitzIslandGenerator
{
    // Identity is derived from the label, not Unity's random stream: decorating a house
    // must never reshuffle scenery, chest placement or match generation.
    private void BuildHouseIdentity(Transform root, BuildingFrame f, float roofY, Material wall, Material roof, bool pitched)
    {
        uint hash=2166136261;
        foreach(char c in root.name) hash=unchecked((hash^c)*16777619);
        int variant=(int)(hash%4);
        float front=f.l*.5f, width=f.w;
        bool alpine=root.name.StartsWith("FrostPeaks_");
        bool western=root.name.StartsWith("OldTown_");
        bool coral=root.name.StartsWith("Undertide_");
        bool farm=root.name.StartsWith("MudFarm_");
        if(root.name.StartsWith("Borough_"))return; // district-specific skyline below
        Material trim=alpine?frostWoodMat:western?roof:coral?roof:trimWhiteMat;
        if(pitched)
        {
            // A front cross-gable, paired dormers, or a long ridge lantern changes the silhouette.
            int count=variant%2==0?1:2;
            for(int i=0;i<count;i++)
            {
                float x=count==1?0:(i==0?-1:1)*width*.24f;
                float dw=width*(count==1?.30f:.20f);
                float y=roofY+(count==1?1.8f:.9f);
                Transform dormer=new GameObject("Identity_RoofDormer_"+i).transform;
                dormer.SetParent(root,false);dormer.localPosition=new Vector3(x,y,front*.52f);
                GrayBox(dormer,"DormerFace",new Vector3(0,.65f,0),new Vector3(dw,1.3f,1.8f),wall);
                GrayBox(dormer,"DormerWindow",new Vector3(0,.72f,.92f),new Vector3(dw*.55f,.7f,.06f),glassMat,false);
                CreatePitchedGableRoof(dormer,dw,1.3f,2f,roof,wall,false);
            }
            if(alpine)
            {
                // Exposed timber braces, outside the walkable shell and clear of the doors.
                foreach(float side in new[]{-1f,1f})
                {
                    var brace=GrayBox(root,"Alpine_TimberBrace",new Vector3(side*width*.35f,roofY-.7f,front+.12f),new Vector3(.2f,1.8f,.18f),trim,false);
                    brace.transform.localRotation=Quaternion.Euler(0,0,side*35);
                }
            }
        }
        else if(western||farm)
        {
            // Different stepped false fronts keep the town's wooden storefront character.
            int steps=2+variant;
            for(int i=0;i<steps;i++)
                GrayBox(root,"Identity_SteppedFalseFront",new Vector3(0,roofY+.35f+i*.5f,front),new Vector3(width*(.85f-i*.13f),.55f,.35f),i%2==0?wall:roof);
        }
        if(coral)
        {
            // Fans of fins on the front parapet, away from roof hatches and rooftop loot.
            int fins=3+variant;
            for(int i=0;i<fins;i++)
            {
                float t=fins==1?0:i/(float)(fins-1)*2-1;
                var fin=GrayBox(root,"Identity_CoralCrownFin",new Vector3(t*width*.36f,roofY+1.2f,front-.25f),new Vector3(.45f,2.4f-Mathf.Abs(t),.55f),roof);
                fin.transform.localRotation=Quaternion.Euler(0,0,-t*24);
            }
        }
        // The entrance remains open; canopies differ in span, depth and support rhythm.
        float span=width*(.46f+variant*.07f), canopyY=3.15f;
        if(!pitched)
            GrayBox(root,"Identity_EntranceCanopy",new Vector3(0,canopyY,front+.85f),new Vector3(span,.22f,1.8f),roof);
        foreach(float side in new[]{-1f,1f})
            GrayBox(root,"Identity_EntrancePilaster",new Vector3(side*(width*.5f-.25f),f.h*.5f,front+.13f),new Vector3(.32f,f.h,.26f),trim,false);
    }

    private void BuildBoroughIdentity(Transform root,int index,float width,float length,float top)
    {
        float front=length*.5f;
        // Each address has a different architectural rhythm and a recognizable upper silhouette.
        int bays=3+index%4;
        for(int i=0;i<bays;i++)
        {
            float x=Mathf.Lerp(-width*.42f,width*.42f,i/(float)(bays-1));
            float bottom=4.3f;
            if(top<=bottom)continue;
            GrayBox(root,"Identity_BoroughFacadeFin",new Vector3(x,(top+bottom)*.5f,front+.25f),new Vector3(index%2==0?.25f:.5f,top-bottom,.55f),index%2==0?boroughLight:boroughMetal,false);
        }
        if(index==1||index==10) // offset twin blades on sealed towers
        {
            foreach(float side in new[]{-1f,1f})
                GrayBox(root,"Identity_SilverlineBlade",new Vector3(side*width*.30f,top+2+index*.12f,0),new Vector3(1.2f,4+index*.24f,length*.7f),boroughLight);
        }
        else if(index==3) // bank's classical pediment above its doorway
        {
            CreatePitchedGableRoof(root,width*.72f,top+.25f,3,boroughLight,boroughStone,false);
        }
        else if(index==7) // newspaper's unmistakable rooftop printing sign
        {
            GrayBox(root,"Identity_GazetteMast",new Vector3(-width*.25f,top+3,0),new Vector3(.35f,6,.35f),boroughMetal);
            GrayBox(root,"Identity_GazetteSign",new Vector3(-width*.25f,top+4,0),new Vector3(8,2,.3f),boroughDark);
            GrayText(root,"PRESS",new Vector3(-width*.25f,top+4,.18f),1.7f,180);
        }
        else if(index==9) // low diner: broad striped canopy
        {
            for(int i=0;i<9;i++)
                GrayBox(root,"Identity_DinerCanopyStripe",new Vector3((i-4)*2,3.05f,front+1.1f),new Vector3(2,.25f,2.3f),i%2==0?boroughWhite:boroughDark);
        }
        else if(index==2||index==11)
        {
            // Hotel's projecting window eyebrows stop above the ground-level circulation.
            for(float y=7;y<top-1;y+=8)
                foreach(float side in new[]{-1f,1f})
                    GrayBox(root,"Identity_HotelWindowHood",new Vector3(side*width*.28f,y,front+.6f),new Vector3(width*.26f,.24f,1.2f),boroughLight,false);
        }
    }
}
