using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.View
{
    public partial class BattleView
    {
        // Effect parameters below are proposed visual values, never read by the simulation.
        void ForgeEvent(BattleEvent e)
        {
            if(Meta.Outgame.P?.ReduceBattleEffects==true)return;
            Vector2 at=e.Pos;
            string key=e.Key??e.Kind.ToString();
            void Pulse(string id,float size=1f,float y=0f,float delay=0f) =>
                _forge.Cue(id,at+Vector2.up*y,size,key,delay);
            switch(e.Kind)
            {
                case FxKind.Damage:_forge.Damage(e,W.Hero.Pos);break;
                case FxKind.WallImpact:
                    var d=e.SrcPos-at;
                    var edge=at+Vector2.ClampMagnitude(d,.37f);
                    _forge.Cue("chipwood",edge,.42f,"wall.hit",0,.11f);
                    if(_viewTime>=_nextBite)
                    {
                        _forge.Cue("rake",edge+Vector2.up*.21f,.58f,"wall.bite");
                        _nextBite=_viewTime+.19f;
                    }
                    break;
                case FxKind.BarricadeBuilt: Pulse("fort",1.09f);break;
                case FxKind.Repair:
                    if(e.Value>0)_forge.Cue("mend",at,.8f,key,e.Key=="medic"?.16f:0f);break;
                case FxKind.SporeLand:Pulse("bloom",Mathf.Clamp(e.Radius,.72f,1.45f));break;
                case FxKind.Spawn:
                    if(DB.Units.TryGetValue(key,out var def) && def.UnitType=="Elite")Pulse("rage",.78f);
                    else Pulse("dust",.49f);
                    break;
                case FxKind.Death:Pulse("vanish",.61f,.28f);break;
                case FxKind.FinalKill:Pulse("final",W.Boss?.Id==e.EntityId?1.47f:1.12f,.08f,.06f);break;
                case FxKind.Portal:Pulse("portal",1.04f);Pulse("soul",.53f,.32f);break;
                case FxKind.BossAppear:Pulse("roar",1.3f,.45f);Pulse("rage",1.04f,.16f,.19f);break;
                case FxKind.EnemyBoost:Pulse("rage",.81f);break;
                case FxKind.CastWarning:Pulse("warning",.92f);break;
                case FxKind.SlotBlocked:Pulse("seal",.96f);break;
                case FxKind.SlotReleased:Pulse("bless",.91f);break;
                case FxKind.Roar:
                    Pulse("roar",1.65f,.55f);
                    foreach(var m in W.Minions)_forge.Cue("curse",m.Pos,.57f,key,.08f);
                    break;
                case FxKind.Summon:Pulse("portal",1.4f);Pulse("bloom",1.12f,.29f);break;
                case FxKind.Cc:
                    Pulse(key=="Stun"?"stun":key=="Freeze"?"frost":"arc",.68f,.12f);break;
                case FxKind.Knockback: Pulse("push",.55f,.26f);break;
                case FxKind.Pull:Pulse("pull",.77f,.1f);break;
                case FxKind.Shockwave:Pulse("quake",Mathf.Clamp(e.Radius*.88f,1.04f,2.6f));break;
                case FxKind.Lightning:Pulse("bolt",.9f);break;
                case FxKind.Coin:Pulse("coin",.72f,-1.35f);break;
                case FxKind.SkillProc:
                    if(!DB.Skills.TryGetValue(key,out var sk))break;
                    bool chosen=S.RunSkills.Contains(key);
                    bool first=_firstSkills.Contains(key);
                    if(sk.OwnerType=="Run" && sk.Owner!="Hero" && e.SourceSlot<0)
                    {
                        foreach(var m in W.Minions)
                            if(m.Tag==sk.Owner)_forge.Proc(e,m.Pos,chosen,first);
                    }
                    else
                    {
                        var from=e.SourceSlot>=0 && e.SourceSlot<_slots.Length?_slots[e.SourceSlot].Pos:W.Hero.Pos;
                        _forge.Proc(e,from,chosen,first);
                    }
                    if(sk.TargetType=="AllMinion" && sk.TriggerType=="WaveStart")
                        foreach(var m in W.Minions)_forge.Cue("rise",m.Pos,.57f,key,.12f);
                    break;
                case FxKind.MultiHit:
                    if(e.Value>=3 && e.Radius>0)Pulse("quake",Mathf.Clamp(e.Radius*.71f,.68f,1.52f));
                    if(e.Radius<=0f && e.Value>=2)Pulse("pierce",.79f,.45f);
                    break;
                case FxKind.Ability:
                    switch(key)
                    {
                        case "SoulCall":Pulse("portal",.86f);Pulse("soul",.86f,.64f);break;
                        case "CheerLanded":Pulse("bless",.71f,-.44f);break;
                        default:Pulse(ForgeBattleEffects.Affinity(key),.88f);break;
                    }
                    break;
            }
        }
        float _nextBite;

        void ForgeBeam(BattleEvent e)
        {
            // Preserve the full length of the piercing ray and the lifesteal return path.
            var to=e.Pos+Vector2.up*.45f;
            var a=e.SrcPos;
            if(e.Key=="PJ_PrismBeam")
            {
                Vector2 normal=Vector2.Perpendicular(e.Pos-a).normalized*.066f;
                SpawnLine(a-normal,e.Pos-normal,new Color(.4f,.92f,1f,.88f),.26f,.135f);
                SpawnLine(a+normal,e.Pos+normal,new Color(1f,.55f,.95f,.9f),.23f,.114f);
                SpawnLine(a,e.Pos,Color.white,.19f,.094f);
                _forge.Cue("prism",a,.73f,e.Key);
            }
            if(e.Key=="PJ_BloodDagger" || e.Key=="PJ_ShieldBash")
            {
                var delta=to-a;
                if(delta.sqrMagnitude<.14f)return;
                var tint=e.Key=="PJ_BloodDagger"?new Color(1f,.16f,.36f,.86f):new Color(1f,.85f,.56f,.67f);
                if(e.SourceSlot>=0 && e.SourceSlot<_slots.Length && S.Board.Slots[e.SourceSlot]!=null)
                    tint=RoleColor(S.Board.Slots[e.SourceSlot].Type.SkillTag);
                SpawnLine(a,to,tint,.122f,.067f);
                _forge.Cue(e.Key=="PJ_BloodDagger"?"dagger":"slice",a+delta.normalized*.22f,.39f,e.Key,0,.18f);
            }
        }

        // Match the flight of the selected card to the board. Actual summon and promotion use their own callbacks.
        void ForgeChoice(ChoiceRow card,Sprite icon,Vector2 origin)
        {
            const float travel=.28f;
            bool wall=card.Family is "SteelFence" or "QuickFix";
            bool upgrade=false;
            string cue=ForgeBattleEffects.Affinity(card.SkillKey!=""?card.SkillKey:card.Family);
            foreach(var k in card.EffectKeys)
            {
                if(!DB.RunEffects.TryGetValue(k,out var row))continue;
                switch(row.EffectType)
                {
                    case "StatMod":
                        var stat=row.StatType??"";
                        if(stat.Contains("Barricade")){wall=true;cue="fort";}
                        else if(stat.Contains("Speed"))cue="haste";
                        else if(stat.Contains("Crit"))cue="rage";
                        else if(stat.Contains("Hp") || stat.Contains("HP"))cue="bless";
                        else if(stat.Contains("Coin") || stat.Contains("Luck"))cue="coin";
                        break;
                    case "HeroHeal":_forge.Cue("heal",S.Map.Hero,.91f,card.Key,travel);break;
                    case "BarricadeRepair":_forge.Cue("mend",S.Map.Barricade,.92f,card.Key,travel);break;
                    case "MinionStarUp":upgrade=true;break;
                    case "JudgeMod":cue="bless";break;
                    case "SummonMinion":cue="call";break;
                }
            }
            void Arrive(Vector2 target, float z)
            {
                var end=target+Vector2.up*.72f;
                if(icon!=null)SpawnSprite(icon,origin,travel,.78f,.42f,(end-origin)/travel,null,false);
                _forge.Cue(cue,target,z,card.Key,travel);
                if(card.Category=="Fusion")_forge.Cue("crown",target,z*1.14f,card.Key,travel+.15f);
            }
            if(wall){Arrive(S.Map.Barricade,1f);return;}
            if(card.TagTarget is "Hero" or "Run"){Arrive(S.Map.Hero,.94f);return;}
            if(upgrade)return;
            foreach(int slot in S.Board.Order)
            {
                var unit=S.Board.Slots[slot];
                if(unit==null || (unit.Type.SkillTag!=card.TagTarget && card.TagTarget!="Minion"))continue;
                Arrive(_slots[slot].Pos,card.TagTarget=="Minion"?.65f:.84f);
                _slots[slot].MergeFlash=.55f;
            }
        }
    }
}
