using UnityEngine;

public partial class BlitzIslandGenerator
{
    private void BuildOldTownInteriors(Material timber,Material lightWood,Material darkWood,Material iron,Material gold)
    {
        Transform saloon=mapRoot.Find("OldTown_Saloon");
        // Long bar and a raised performance end create a hall fight with a sheltered service route.
        GrayBox(saloon,"Saloon_LongBar",new Vector3(-5, .85f,0),new Vector3(1.5f,1.7f,12),darkWood);
        GrayBox(saloon,"Saloon_BackBar",new Vector3(-8.7f,1.9f,0),new Vector3(.7f,3.6f,12),timber);
        foreach(float z in new[]{-4f,0f,4f})
        {
            GrayBox(saloon,"Saloon_BottleShelf",new Vector3(-8,2.3f,z),new Vector3(.9f,.18f,3),lightWood);
            GrayBox(saloon,"Saloon_Table",new Vector3(3.3f,.6f,z),new Vector3(2,1.2f,2),timber);
        }
        TacticRamp(saloon,"Saloon_StageAccess",new Vector3(-4,.1f,-4.3f),new Vector3(-4,.5f,-6),2.5f,timber);
        GrayBox(saloon,"Saloon_Stage",new Vector3(-4,.25f,-7.5f),new Vector3(6,.5f,3),timber);
        GrayBox(saloon,"Saloon_UprightPiano",new Vector3(-5.5f,1.1f,-8),new Vector3(2.4f,1.7f,.9f),darkWood);
        GrayBox(saloon,"Saloon_PianoKeys",new Vector3(-5.5f,1.3f,-7.4f),new Vector3(2,.15f,.35f),trimWhiteMat,false);
        CreateLootChest(saloon,new Vector3(-7,.14f,3));
        GrayText(saloon,"SILVER TROT SALOON",new Vector3(-8.1f,3.1f,0),1.1f,270);

        Transform bank=mapRoot.Find("OldTown_Bank");
        BuildBankInterior(bank,timber,iron,gold,"FrontierBank");
        CreateLootChest(bank,new Vector3(4,.14f,6));
        // The ground-floor bank chest sits INSIDE the accessible vault, rather than behind its wall.
        foreach(var chest in bank.GetComponentsInChildren<PigLootChest>())
            if(chest.transform.localPosition.y<1)
            {chest.transform.localPosition=new Vector3(-5.5f,.14f,-7);chest.worldPosition=chest.transform.position;break;}

        Transform sheriff=mapRoot.Find("OldTown_SheriffOffice");
        GrayBox(sheriff,"Sheriff_Desk",new Vector3(-4.5f,.7f,4.5f),new Vector3(3,1.4f,1.6f),timber);
        GrayBox(sheriff,"Sheriff_GunRack",new Vector3(-8,1.7f,4.5f),new Vector3(.7f,3.2f,4),darkWood);
        GrayBox(sheriff,"Sheriff_EvidenceCabinet",new Vector3(4.8f,1.3f,-5.5f),new Vector3(2,2.6f,4),iron);
        // Bars flank a 2.6m cell opening. The rear building exit remains on the central aisle.
        for(float x=-8.5f;x<=-2.5f;x+=.65f)
            GrayBox(sheriff,"Sheriff_CellBars",new Vector3(x,1.8f,-3),new Vector3(.12f,3.4f,.18f),iron);
        GrayBox(sheriff,"Sheriff_CellSide",new Vector3(-2.5f,1.8f,-7.6f),new Vector3(.25f,3.4f,3.6f),iron);
        GrayBox(sheriff,"Sheriff_CellDoorHeader",new Vector3(-2.5f,3.1f,-4.4f),new Vector3(.25f,.8f,2.8f),iron);
        GrayBox(sheriff,"Sheriff_CellBunk",new Vector3(-7.7f,.5f,-7),new Vector3(1.4f,1,3.3f),timber);
        CreateLootChest(sheriff,new Vector3(-5,.14f,6.5f));
        GrayText(sheriff,"HOLDING CELLS",new Vector3(-5.5f,3.4f,-2.8f),.8f,180);

        for(int i=0;i<OldTownHomeSites.Length;i++)
        {
            Transform home=mapRoot.Find("OldTown_Homestead_"+(i+1).ToString("00"));
            if(i%3==0)
            {
                GrayBox(home,"Home_RanchWorkBench",new Vector3(-6.5f,.8f,3),new Vector3(2,1.6f,6),timber);
                GrayBox(home,"Home_RanchSaddleRack",new Vector3(-7,1.6f,-4),new Vector3(1.3f,3.2f,3),darkWood);
                GrayBox(home,"Home_SleepingBunk",new Vector3(3,.5f,4.5f),new Vector3(2.8f,1,3),lightWood);
            }
            else if(i%3==1)
            {
                GrayBox(home,"Home_Hearth",new Vector3(-7,1.5f,3.5f),new Vector3(1.5f,3,4),rockMat);
                GrayBox(home,"Home_FamilyTable",new Vector3(-3,.7f,3),new Vector3(2,1.4f,3),timber);
                GrayBox(home,"Home_SleepingScreen",new Vector3(.8f,1.5f,-3),new Vector3(4,3,.25f),lightWood);
                GrayBox(home,"Home_Bed",new Vector3(2.6f,.5f,-6),new Vector3(2.2f,1,3),darkWood);
            }
            else
            {
                GrayBox(home,"Home_StoreRoomShelves",new Vector3(-6.5f,1.6f,-3),new Vector3(1.2f,3.2f,7),darkWood);
                GrayBox(home,"Home_KitchenIsland",new Vector3(-4,.7f,4),new Vector3(2,1.4f,4),lightWood);
                GrayBox(home,"Home_SupplyPartition",new Vector3(3.4f,1.3f,0),new Vector3(4,2.6f,.4f),timber);
            }
        }
    }

    private void BuildBankInterior(Transform bank,Material wood,Material metal,Material gold,string prefix)
    {
        // Split teller line: the central public aisle and the staff flank both remain usable.
        foreach(float x in new[]{-5f,3.8f})
        {
            GrayBox(bank,prefix+"_TellerCounter",new Vector3(x,.85f,2.6f),new Vector3(4.8f,1.7f,1.2f),wood);
            foreach(float dx in new[]{-1.8f,1.8f})GrayBox(bank,prefix+"_TellerGrille",new Vector3(x+dx,2.3f,2.6f),new Vector3(.12f,1.5f,.12f),metal);
            GrayBox(bank,prefix+"_TellerHeader",new Vector3(x,3,2.6f),new Vector3(4.8f,.2f,.2f),metal);
        }
        GrayBox(bank,prefix+"_VaultBack",new Vector3(-5.5f,1.8f,-9.4f),new Vector3(7,3.6f,.45f),metal);
        GrayBox(bank,prefix+"_VaultSide",new Vector3(-9,1.8f,-6.3f),new Vector3(.45f,3.6f,6.5f),metal);
        GrayBox(bank,prefix+"_VaultSide",new Vector3(-2,1.8f,-6.3f),new Vector3(.45f,3.6f,6.5f),metal);
        foreach(float x in new[]{-8.3f,-2.7f})GrayBox(bank,prefix+"_VaultDoorJamb",new Vector3(x,1.8f,-3),new Vector3(1.4f,3.6f,.5f),metal);
        GrayBox(bank,prefix+"_VaultHeader",new Vector3(-5.5f,3.3f,-3),new Vector3(7,.6f,.6f),metal);
        var door=GrayBox(bank,prefix+"_OpenVaultDoor",new Vector3(-8.1f,1.5f,-1.3f),new Vector3(.5f,3,2.5f),metal);
        door.transform.localRotation=Quaternion.Euler(0,-20,0);
        for(int i=0;i<3;i++)GrayBox(bank,prefix+"_GoldBullion",new Vector3(-7.5f,.45f+i*.32f,-7.7f),new Vector3(1.4f,.28f,.8f),gold);
        GrayText(bank,"TELLERS",new Vector3(0,3.2f,3.3f),1,180);
        GrayText(bank,"VAULT",new Vector3(-5.5f,3.2f,-2.6f),.8f,180);
    }

    private void BuildBoroughInterior(Transform tower,int index)
    {
        if(index==0) // HQ lobby: security channel and boardroom wings
        {
            GrayBox(tower,"HQ_SecurityDesk",new Vector3(-5,.9f,5),new Vector3(5,1.8f,2),boroughMetal);
            GrayBox(tower,"HQ_RecordsScreen",new Vector3(-5,1.5f,-1),new Vector3(6,3,.4f),boroughStone);
            GrayBox(tower,"HQ_BoardroomTable",new Vector3(3,.65f,-4),new Vector3(3,1.3f,6),boroughDark);
            GrayText(tower,"SECURITY / BOARDROOM",new Vector3(0,3.2f,11.5f),.9f);
        }
        else if(index==2) // hotel has a reception loop and a separate side entrance
        {
            GrayBox(tower,"Hotel_Reception",new Vector3(-5,.8f,4),new Vector3(5,1.6f,1.5f),boroughDark);
            GrayBox(tower,"Hotel_KeyCabinet",new Vector3(-8,2,4),new Vector3(.6f,3,4),boroughStone);
            foreach(float z in new[]{-6f,1f})GrayBox(tower,"Hotel_LoungeSofa",new Vector3(3,.7f,z),new Vector3(2.5f,1.4f,3),boroughLight);
            GrayBox(tower,"Hotel_LobbyScreen",new Vector3(-4,1.5f,-3),new Vector3(6,3,.3f),boroughStone);
        }
        else if(index==6)
        {
            TacticRamp(tower,"Theater_StageAccess",new Vector3(0,.1f,-3.5f),new Vector3(0,.56f,-6),3,boroughDark);
            GrayBox(tower,"Theater_Stage",new Vector3(-1,.28f,-8),new Vector3(14,.56f,4),boroughDark);
            GrayBox(tower,"Theater_Screen",new Vector3(-1,2.5f,-9.6f),new Vector3(13,3.2f,.3f),boroughWhite);
            foreach(float x in new[]{-5f,3f})foreach(float z in new[]{-3f,2f,7f})
                GrayBox(tower,"Theater_SeatRow",new Vector3(x,.7f,z),new Vector3(4,1.4f,1.4f),boroughStone);
        }
        else if(index==9)
        {
            GrayBox(tower,"Diner_LongCounter",new Vector3(-6,.8f,0),new Vector3(1.4f,1.6f,14),boroughMetal);
            foreach(float z in new[]{-6f,0f,6f})
            {
                GrayBox(tower,"Diner_BoothBack",new Vector3(4.5f,1.1f,z),new Vector3(5,2.2f,.4f),boroughDark);
                GrayBox(tower,"Diner_BoothTable",new Vector3(4,.6f,z+1.8f),new Vector3(2,1.2f,2),boroughLight);
            }
        }
        else if(index==3)BuildBankInterior(tower,boroughStone,boroughMetal,boroughWhite,"BoroughBank");
    }

    private void RedistributeBoroughLoot(Transform root)
    {
        float storyRise=Mathf.Max(MIN_STORY_HEIGHT,8.8f*propScale)+.3f*propScale;
        Transform hq=mapRoot.Find("Borough_BossHeadquarters"),hotel=mapRoot.Find("Borough_GrandHotel");
        foreach(int story in new[]{2,6,10})CreateLootChest(hq,new Vector3(0,.18f*propScale+story*storyRise+.05f,-10.6f));
        foreach(int story in new[]{2,6})CreateLootChest(hotel,new Vector3(0,.18f*propScale+story*storyRise+.05f,-10.6f));
        CreateLootChest(mapRoot.Find("Borough_BossBank"),new Vector3(-5.5f,.14f,-6.7f));
        CreateLootChest(mapRoot.Find("Borough_BijouTheater"),new Vector3(-6,.65f,-8));
        CreateLootChest(mapRoot.Find("Borough_CornerDiner"),new Vector3(-3,.14f,-8));
        foreach(string name in new[]{"ArgentApartments","CrownOffices"})CreateLootChest(mapRoot.Find("Borough_"+name),new Vector3(-4,.14f,5));
        foreach(float x in new[]{-93f,93f})foreach(float z in new[]{-87f,87f})foreach(float side in new[]{-1f,1f})
            CreateLootChest(root,new Vector3(x+side*8,.18f,z-10));
        foreach(string name in new[]{"SilverlineTower","EveningGazette","WestExchange","EastTower","MonochromeSuites"})
            CreateLootChest(mapRoot.Find("Borough_"+name),new Vector3(-4,.14f,4));
    }

    private void ConnectBoroughRoofs()
    {
        Transform a=mapRoot.Find("Borough_ArgentApartments"),b=mapRoot.Find("Borough_CrownOffices");
        float roof=MakeBuildingFrame(24,24,Mathf.Max(MIN_STORY_HEIGHT,8.8f*propScale),2,true).StoryY(2);
        Vector3 p=a.position+Vector3.up*roof,q=b.position+Vector3.up*roof;
        // Open the parapets at the bridge landings, retaining cover on either side.
        foreach(Transform building in new[]{a,b})
        {
            foreach(Transform child in building)
                if(child.name=="RoofParapet_Side"&&Mathf.Sign(child.position.x-building.position.x)==Mathf.Sign((p.x+q.x)*.5f-building.position.x))
                {
                    float x=child.localPosition.x;child.gameObject.SetActive(false);
                    foreach(float z in new[]{-7f,7f})GrayBox(building,"Borough_BridgeLandingCover",new Vector3(x,roof+.5f,z),new Vector3(.24f,1,10),boroughStone);
                }
        }
        Transform bridge=TacticRoot(mapRoot,"Borough_RooftopConnection",(p+q)*.5f);
        GrayBox(bridge,"Borough_SkybridgeDeck",new Vector3(0,-.12f,0),new Vector3(Mathf.Abs(q.x-p.x),.24f,4),boroughMetal);
        foreach(float z in new[]{-1.9f,1.9f})GrayBox(bridge,"Borough_SkybridgeCover",new Vector3(0,.55f,z),new Vector3(Mathf.Abs(q.x-p.x),1.1f,.2f),boroughStone);
        GrayBox(bridge,"Borough_SkybridgeCanopy",new Vector3(0,3.6f,0),new Vector3(14,.3f,4.5f),boroughDark);
        var nav=new PigBuildingNav("Borough_RooftopConnection",bridge,64,5,5,0,5,1);
        int left=nav.AddNode(p+Vector3.up*.08f,0),mid=nav.AddNode((p+q)*.5f+Vector3.up*.08f,0),right=nav.AddNode(q+Vector3.up*.08f,0);
        nav.exits.Add(left);nav.exits.Add(right);nav.rooms.Add(mid);nav.Link(left,mid);nav.Link(mid,right);buildingNavs.Add(nav);
    }
}
