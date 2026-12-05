using System.Collections.Generic;
using UnityEngine;

public partial class BlitzIslandGenerator
{
    private sealed class BespokeNavigation
    {
        public Transform root;
        public PigBuildingNav nav;
        public float width, length, step;
        public float[] levels;
    }
    private readonly List<BespokeNavigation> bespokeNavigation = new List<BespokeNavigation>();

    private void RegisterBespokeNavigation(Transform root, PigBuildingNav nav, float width, float length,
        float step = 2.6f, params float[] levels)
    {
        bespokeNavigation.Add(new BespokeNavigation {root=root,nav=nav,width=width,length=length,step=step,
            levels=levels.Length==0?new[]{.12f}:levels});
    }

    // Rebuild ground-floor visibility after the actual furniture/arches exist. Ramps and upper-storey
    // graphs are retained, while a local grid gives bots paths around counters, cells and courtyard cover.
    private void RebuildBespokeNavigation()
    {
        Physics.SyncTransforms();
        int added=0;
        foreach(var plan in bespokeNavigation)
        {
            PigBuildingNav nav=plan.nav;
            bool PointClear(Vector3 p) => !Physics.CheckCapsule(p+Vector3.up*.95f,p+Vector3.up*1.2f,.63f,~(1<<2),QueryTriggerInteraction.Ignore);
            bool LinkClear(Vector3 a,Vector3 b)
            {
                Vector3 d=b-a;
                return d.sqrMagnitude>.001f && !Physics.SphereCast(a+Vector3.up*1.15f,.61f,d.normalized,out _,d.magnitude,~(1<<2),QueryTriggerInteraction.Ignore);
            }
            int original=nav.nodes.Count;
            var usable=new List<bool>();
            for(int i=0;i<original;i++)usable.Add(nav.nodeStory[i]>=plan.levels.Length || PointClear(nav.nodes[i]));
            for(int i=0;i<original;i++)
                for(int k=nav.links[i].Count-1;k>=0;k--)
                {
                    int j=nav.links[i][k];
                    if(!usable[i]||!usable[j]||((nav.nodeStory[i]<plan.levels.Length||nav.nodeStory[j]<plan.levels.Length)&&!LinkClear(nav.nodes[i],nav.nodes[j])))
                    {
                        nav.links[i].RemoveAt(k);
                    }
                }
            nav.rooms.RemoveAll(i=>!usable[i]);
            var cells=new Dictionary<Vector3Int,List<int>>();
            Vector3Int Cell(Vector3 p,int story) => new Vector3Int(Mathf.FloorToInt(p.x/plan.step),story,Mathf.FloorToInt(p.z/plan.step));
            void Put(int node,int story)
            {
                var key=Cell(nav.nodes[node],story);
                if(!cells.TryGetValue(key,out var list))cells[key]=list=new List<int>();
                list.Add(node);
            }
            for(int i=0;i<original;i++)if(usable[i]&&nav.nodeStory[i]<=0)Put(i,0);
            for(int floor=0;floor<plan.levels.Length;floor++)
            {
                float y=plan.levels[floor];
                if(floor>0)for(int i=0;i<original;i++)if(nav.nodeStory[i]==floor)Put(i,floor);
                for(float z=-plan.length*.5f+1;z<plan.length*.5f;z+=plan.step)
                    for(float x=-plan.width*.5f+1;x<plan.width*.5f;x+=plan.step)
                    {
                        Vector3 p=plan.root.TransformPoint(new Vector3(x,y,z));
                        if(!PointClear(p)||!Physics.Raycast(p+Vector3.up*.3f,Vector3.down,.8f,~(1<<2),QueryTriggerInteraction.Ignore))continue;
                        int n=nav.AddNode(p,floor);Put(n,floor);added++;
                    }
            }
            foreach(var pair in cells)foreach(int a in pair.Value)
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++)
                {
                    if(!cells.TryGetValue(pair.Key+new Vector3Int(dx,0,dz),out var nearby))continue;
                    foreach(int b in nearby)
                        if(b>a&&(nav.nodes[a]-nav.nodes[b]).sqrMagnitude<plan.step*plan.step*2.3f&&LinkClear(nav.nodes[a],nav.nodes[b]))nav.Link(a,b);
                }
            if(nav.rooms.Count==0)
            {
                var seen=new HashSet<int>();var queue=new Queue<int>();
                foreach(int exit in nav.exits)queue.Enqueue(exit);
                while(queue.Count>0)
                {
                    int n=queue.Dequeue();if(!seen.Add(n))continue;
                    foreach(int other in nav.links[n])queue.Enqueue(other);
                    if(nav.nodeStory[n]<0)continue;
                    bool spaced=true;foreach(int room in nav.rooms)if((nav.nodes[room]-nav.nodes[n]).sqrMagnitude<36)spaced=false;
                    if(spaced&&nav.rooms.Count<8)nav.rooms.Add(n);
                }
            }
        }
        Debug.Log($"[DistrictNavigation] {bespokeNavigation.Count} bespoke interiors/courtyards; {added} clearance-tested waypoints.");
    }

    private Transform TacticRoot(Transform parent,string name,Vector3 at,float yaw=0)
    {
        var t=new GameObject(name).transform;t.SetParent(parent,false);t.localPosition=at;t.localRotation=Quaternion.Euler(0,yaw,0);return t;
    }

    // A true curved opening, with solid wedge-shaped voussoirs rather than a blocking rectangular header.
    private void TacticArch(Transform parent,string name,Vector3 at,float yaw,float opening,float spring,float depth,Material mat)
    {
        Transform root=TacticRoot(parent,name,at,yaw);
        float radius=opening*.5f,thickness=.65f;
        foreach(float s in new[]{-1f,1f})GrayBox(root,name+"_Pier",new Vector3(s*(radius+thickness*.5f),spring*.5f,0),new Vector3(thickness,spring,depth),mat);
        var v=new List<Vector3>();var tris=new List<int>();
        const int segments=12;
        for(int i=0;i<segments;i++)
        {
            float a=i*Mathf.PI/segments,b=(i+1)*Mathf.PI/segments;
            int k=v.Count;
            foreach(float z in new[]{-depth*.5f,depth*.5f})
            {
                v.Add(new Vector3(Mathf.Cos(a)*radius,spring+Mathf.Sin(a)*radius,z));
                v.Add(new Vector3(Mathf.Cos(b)*radius,spring+Mathf.Sin(b)*radius,z));
                v.Add(new Vector3(Mathf.Cos(a)*(radius+thickness),spring+Mathf.Sin(a)*(radius+thickness),z));
                v.Add(new Vector3(Mathf.Cos(b)*(radius+thickness),spring+Mathf.Sin(b)*(radius+thickness),z));
            }
            int[] faces={0,2,1,1,2,3,4,5,6,5,7,6,0,1,4,1,5,4,2,6,3,3,6,7,0,4,2,2,4,6,1,3,5,3,7,5};
            foreach(int n in faces)tris.Add(k+n);
        }
        HogMesh(root,name+"_CurvedArch",v,tris,mat,true);
    }

    private void TacticRamp(Transform parent,string name,Vector3 bottom,Vector3 top,float width,Material mat)
    {
        Vector3 d=top-bottom;float length=new Vector2(d.x,d.z).magnitude;
        Transform root=TacticRoot(parent,name,bottom,Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg);
        float w=width*.5f,h=d.y;
        var v=new List<Vector3>{new Vector3(-w,-.15f,0),new Vector3(w,-.15f,0),new Vector3(-w,-.15f,length),new Vector3(w,-.15f,length),new Vector3(-w,h,length),new Vector3(w,h,length)};
        HogMesh(root,name+"_Slope",v,new List<int>{0,4,1,1,4,5,0,2,4,1,5,3,2,3,5,2,5,4,0,1,2,1,3,2},mat,true);
    }

    private PigBuildingNav TacticNav(string name,Transform root,float width,float length,float roof,float step=2.6f)
    {
        var nav=new PigBuildingNav(name,root,width,length,roof,.12f,roof,1);
        int center=nav.AddNode(root.TransformPoint(new Vector3(0,.12f,0)),0);nav.rooms.Add(center);
        foreach(Vector3 p in new[]{new Vector3(0,.12f,length*.5f+1),new Vector3(0,.12f,-length*.5f-1),new Vector3(width*.5f+1,.12f,0),new Vector3(-width*.5f-1,.12f,0)})
        {int n=nav.AddNode(root.TransformPoint(p),-1);nav.exits.Add(n);}
        buildingNavs.Add(nav);RegisterBespokeNavigation(root,nav,width,length,step);return nav;
    }
}
