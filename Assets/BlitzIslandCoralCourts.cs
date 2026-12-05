using UnityEngine;
using System.Collections.Generic;

public partial class BlitzIslandGenerator
{
    private void BuildCoralPavilion(Transform parent,Vector2 p,int index,Material coral,Material pearl,Material teal)
    {
        Transform root=TacticRoot(parent,"Undertide_CoralPavilion_"+index,new Vector3(p.x,0,p.y));
        // An annular shell surrounds an open-air interior. Four broad mouths cut the curved wall.
        for(int i=0;i<32;i++)
        {
            float angle=(i+.5f)*Mathf.PI*2/32;
            if(Mathf.Abs(Mathf.Sin(angle*2))<.4f)continue;
            var wall=GrayBox(root,"CoralPavilion_CurvedWall",new Vector3(Mathf.Cos(angle)*13,2.8f,Mathf.Sin(angle)*13),new Vector3(.8f,5.6f,2.7f),index%2==0?coral:pearl);
            wall.transform.localRotation=Quaternion.Euler(0,-angle*Mathf.Rad2Deg,0);
        }
        HogRing(root,"CoralPavilion_ShellRoof",.52f,1,15,15,6.8f,5.6f,teal,true);
        for(int i=0;i<4;i++)
        {
            float angle=i*Mathf.PI*.5f;
            TacticArch(root,"CoralPavilion_CoralArch",new Vector3(Mathf.Cos(angle)*13,0,Mathf.Sin(angle)*13),90-angle*Mathf.Rad2Deg,6.5f,2.6f,1.3f,coral);
        }
        // Offset alcoves divide the sheltered ring from the open court without closing the centre crossing.
        foreach(float side in new[]{-1f,1f})
            GrayBox(root,"CoralPavilion_PearlScreen",new Vector3(side*7.5f,1.2f,side*6.5f),new Vector3(4,2.4f,.7f),pearl);
        foreach(Vector3 chest in new[]{new Vector3(-7,.16f,6),new Vector3(7,.16f,-6),new Vector3(-9,.16f,3)})CreateLootChest(root,chest);
        TacticNav(root.name,root,33,33,8);
    }

    private void BuildTidePalaceCourts(Transform parent,Material coral,Material pearl,Material teal)
    {
        Transform root=TacticRoot(parent,"Undertide_TidePalace",Vector3.zero);
        // Low outer courts and a covered ring replace the stacked house. The middle remains open to the sky.
        HogRing(root,"Palace_CourtyardPaving",0,1,28,28,.12f,.12f,pearl,true);
        HogRing(root,"Palace_ArcadeRoof",.66f,1,27,27,7.5f,7.5f,teal,true);
        for(int i=0;i<32;i++)
        {
            float angle=(i+.5f)*Mathf.PI*2/32;
            if(Mathf.Abs(Mathf.Sin(2*angle))<.32f)continue;
            var wall=GrayBox(root,"Palace_CurvedCourtWall",new Vector3(Mathf.Cos(angle)*26,2.4f,Mathf.Sin(angle)*26),new Vector3(.8f,4.8f,5.3f),pearl);
            wall.transform.localRotation=Quaternion.Euler(0,-angle*Mathf.Rad2Deg,0);
            if(i%4==1)
            {
                Vector3 at=new Vector3(Mathf.Cos(angle)*18,0,Mathf.Sin(angle)*18);
                GrayBox(root,"Palace_ArcadeColumn",at+Vector3.up*3.75f,new Vector3(1,7.5f,1),coral);
            }
        }
        for(int i=0;i<4;i++)
        {
            float angle=i*Mathf.PI*.5f;
            TacticArch(root,"Palace_CoralGateway",new Vector3(Mathf.Cos(angle)*26,.12f,Mathf.Sin(angle)*26),90-angle*Mathf.Rad2Deg,8,3.5f,1.8f,coral);
            // Small courtyards sit off the crossing axes, with an open and a sheltered side.
            float a=angle+Mathf.PI/4;
            Vector3 q=new Vector3(Mathf.Cos(a)*13,0,Mathf.Sin(a)*13);
            GrayBox(root,"Palace_PearlSeat",q+Vector3.up*.7f,new Vector3(4,1.4f,1.8f),pearl);
            CreateLootChest(root,new Vector3(Mathf.Cos(a)*22,.2f,Mathf.Sin(a)*22));
        }
        CreateLootChest(root,new Vector3(12,.2f,0));
        TacticNav("Undertide_TidePalace",root,60,60,10,2.6f);
    }
}
