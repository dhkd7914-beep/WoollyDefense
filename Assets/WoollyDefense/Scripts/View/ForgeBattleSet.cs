using System.Collections.Generic;
using UnityEngine;
using VfxForge;
using WoollyDefense.Battle;

namespace WoollyDefense.View
{
    // Keep all baked prefab dependencies reachable from the game build.
    public sealed class ForgeBattleSet : ScriptableObject
    {
        public GameObject[] combat;
    }

    internal sealed partial class ForgeBattleEffects
    {
        readonly ForgeBattleSet set = Resources.Load<ForgeBattleSet>("ForgeBattleSet");
        readonly Transform root;
        readonly List<VfxForgePlayer> active = new List<VfxForgePlayer>();
        readonly Dictionary<GameObject,Stack<VfxForgePlayer>> spare = new Dictionary<GameObject,Stack<VfxForgePlayer>>();
        readonly Dictionary<VfxForgePlayer,GameObject> template = new Dictionary<VfxForgePlayer,GameObject>();
        readonly List<(string key,Vector2 at)> hits = new List<(string,Vector2)>();
        bool Enabled => Application.isPlaying && set && Meta.Outgame.P?.ReduceBattleEffects!=true;

        public void Advance(float dt)
        {
            hits.Clear();
            Timers(dt);
            if(dt<=0f) return;
            for(int i=active.Count-1;i>=0;i--)
            {
                var p=active[i];
                p.Step(dt);
                if(!p.Done)continue;
                active.RemoveAt(i);
                p.gameObject.SetActive(false);
                spare[template[p]].Push(p);
            }
        }

        bool Show(GameObject prefab, Vector2 pos, float scale)
        {
            if(!prefab)return false;
            if(!spare.TryGetValue(prefab,out var stack))spare.Add(prefab,stack=new Stack<VfxForgePlayer>());
            VfxForgePlayer p;
            if(stack.Count!=0){p=stack.Pop();p.gameObject.SetActive(true);}
            else
            {
                p=Object.Instantiate(prefab,root).GetComponent<VfxForgePlayer>();
                p.Manual=true;p.DestroyOnFinish=false;p.KillAtJudgeEnd=false;
                template.Add(p,prefab);
                // Back layers always sit between the play field and units, even near the top of the map.
                foreach(var r in p.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    if(r.sortingOrder<0)r.sortingOrder-=15000;
            }
            p.LaunchAt(pos,Quaternion.identity,scale,VfxFlight.None);
            p.Step(0.006f);
            active.Add(p);
            return true;
        }
    }
}
