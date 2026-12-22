using System.Collections.Generic;
using UnityEngine;
using WoollyDefense.Battle;
using WoollyDefense.Data;
using WoollyDefense.Run;

namespace WoollyDefense.View
{
    // 전투 시간만 사용한다. 투사체 궤적과 피해 판정은 BattleWorld가 계속 소유한다.
    internal sealed partial class ForgeBattleEffects
    {
        readonly Dictionary<string, GameObject> fx = new Dictionary<string, GameObject>();
        readonly List<(float at,string cue,Vector2 point,float size,string key)> pending =
            new List<(float,string,Vector2,float,string)>();
        readonly List<(string cue,Vector2 point,float until)> accents =
            new List<(string,Vector2,float)>();
        float clock;
        public ForgeBattleEffects(Transform host)
        {
            root=host;
            if(set==null || set.combat==null)return;
            const string prefix="Recipe_wool_";
            foreach(var go in set.combat)
                if(go && go.name.StartsWith(prefix,System.StringComparison.Ordinal))
                    fx.Add(go.name.Substring(prefix.Length),go);
        }

        void Timers(float dt)
        {
            clock+=dt;
            for(int i=accents.Count-1;i>=0;--i)
                if(clock>=accents[i].until)accents.RemoveAt(i);
            if(!Enabled){pending.Clear();return;}
            for(int i=pending.Count-1;i>=0;--i)
            {
                var a=pending[i];
                if(clock<a.at)continue;
                pending.RemoveAt(i);
                Cue(a.cue,a.point,a.size,a.key);
            }
        }

        // 한 프레임에 겹친 피해는 이펙트만 묶는다. 숫자, 효과음, 판정은 별도로 유지.
        public bool Cue(string name,Vector2 at,float scale,string key,float delay=0f,float cooldown=.072f)
        {
            if(!Enabled || name==null || !fx.TryGetValue(name,out var prefab))return false;
            if(delay>0f){pending.Add((clock+delay,name,at,scale,key));return true;}
            bool essential=name is "break" or "final" or "fort" or "crown" or "seal" or "warning" or "mend" or "roar";
            if(!essential && active.Count>=42)return false;
            if(name is not ("break" or "final" or "seal" or "warning"))
                foreach(var a in accents)
                    if(a.cue==name && (at-a.point).sqrMagnitude<.19f)return true;
            if(cooldown>0f)accents.Add((name,at,clock+cooldown));
            return Show(prefab,at,scale);
        }

        internal static string Impact(string key) => key switch
        {
            "PJ_HeroSlash"=>"slice", "PJ_ShieldBash"=>"shield", "PJ_Hammer"=>"blunt",
            "PJ_SwordWave" or "PJ_SwordWaveSkill" or "PJ_SwordWavePierce"=>"sword",
            "PJ_Arrow"=>"pierce", "PJ_Bullet"=>"shoot", "PJ_Heal"=>"bless",
            "PJ_MagicOrb"=>"magic", "PJ_Lightning"=>"bolt", "PJ_Explosion" or "PJ_Meteor"=>"fire",
            "PJ_Illusion"=>"lash", "PJ_Ice"=>"ice", "PJ_SmallBlast"=>"blast",
            "PJ_Shockwave"=>"quake", "PJ_PoisonMushroom"=>"bloom", "PJ_CheerMushroom"=>"bless",
            "PJ_SupportPlane"=>"blast", "PJ_PrismBeam"=>"prism", "PJ_PaladinDash"=>"ward",
            "PJ_SoulOrb"=>"soul", "PJ_BloodDagger"=>"dagger", "PJ_FrostShard"=>"crystal",
            _=>null
        };

        // 발사자와 명중 지점을 이어 주는 짧은 발사광. 지면형은 실제 착탄점에서만 재생한다.
        public bool Launch(Projectile p)
        {
            if(!Enabled)return false;
            string n=p.Def.Key switch
            {
                "PJ_Hammer" or "PJ_SupportPlane" or "PJ_Bullet" or "PJ_Meteor"=>"shoot",
                "PJ_Arrow"=>"pierce","PJ_FrostShard"=>"crystal","PJ_SoulOrb"=>"soul",
                "PJ_PoisonMushroom" or "PJ_CheerMushroom"=>"spore",
                "PJ_HeroSlash" or "PJ_SwordWave" or "PJ_SwordWavePierce" or "PJ_SwordWaveSkill"=>"slice",
                _=>"magic"
            };
            return Cue(n,p.Origin+p.Dir*.19f,.34f,p.Def.Key,0,.18f);
        }

        public bool Contact(BattleEvent e,string tag=null)
        {
            if(!Enabled)return false;
            var n=Impact(e.Key);
            var at=e.Pos;
            float z=.64f;
            if(e.Key=="PJ_HeroSlash" && e.Value>1.5f){n="sword";z=1.04f;}
            else if(e.Key=="PJ_ShieldBash")
            {
                n=tag switch
                {
                    "SwordLam"=>"slice","DancerLam"=>"lash","DarkLam" or "ShadowLam"=>"dagger",
                    "PaladinLam"=>"prism","BoomLam"=>"blast","MeeLam"=>"blunt",_=>"shield"
                };
            }
            switch(n)
            {
                case "sword": if(z<1)z=.81f;break;
                case "fire":z=e.Key=="PJ_Meteor"?1.12f:.86f;break;
                case "ice":z=.99f;break;
                case "bolt":z=.96f;break;
                case "quake":z=Mathf.Clamp(e.Radius*.83f,1.02f,2.7f);break;
                case "bloom":z=.95f;break;
                case "ward":z=.84f;break;
                default:
                    at+=Vector2.up*.46f;
                    if(n=="blast" || n=="prism")z=.91f;
                    if(n=="pierce" || n=="shoot")z=.5f;
                    break;
            }
            bool played=Cue(n,at,z,e.Key);
            if(played)hits.Add((e.Key,e.Pos));
            return played;
        }

        public bool Area(BattleEvent e)
        {
            if(!Enabled)return false;
            foreach(var h in hits)
                if(h.key==e.Key && (h.at-e.Pos).sqrMagnitude<.0025f)return true;
            return Contact(e);
        }

        public bool Restore(BattleEvent e,Vector2 hero)
        {
            if(e.Value<=0)return false;
            if(e.Key!="hero")return Cue("bless",e.Pos,.57f,e.Key);
            if(e.FromHero && (hero-e.Pos).sqrMagnitude<.01f)
            {
                Cue("soul",e.SrcPos+Vector2.up*.47f,.52f,"drain");
                return Cue("heal",hero,.71f,e.Key,0,.33f);
            }
            return Cue("heal",hero,1.04f,e.Key,0,.33f);
        }

        public void Damage(BattleEvent e,Vector2 hero)
        {
            if(!Enabled || e.Value<=0f)return;
            if(e.Key=="hero"){Cue("rake",hero+Vector2.up*.69f,1.05f,"hero");return;}
            var at=e.Pos-Vector2.up*.49f;
            if(e.Crit)Cue("crit",at,.88f,e.Key??"crit",0,.14f);
            var n=e.Key switch
            {
                "spore"=>"spore","thorns"=>"spike","burn"=>"ember","PS_TankLam1"=>"thorn",
                "PS_GoddessLam1"=>"prism",_=>null
            };
            if(n!=null)Cue(n,at,n=="spore"?.39f:.62f,e.Key,0,.16f);
            else if(!e.Crit && !string.IsNullOrEmpty(e.Key) && DB.Skills.TryGetValue(e.Key,out var skill)
                    && string.IsNullOrEmpty(skill.ProjectileKey))
                Cue("strike",at,.55f,e.Key);
        }

        public static string Affinity(string key)
        {
            if(string.IsNullOrEmpty(key))return "rise";
            if(key.Contains("Frost") || key.Contains("RobeLam"))return "frost";
            if(key.Contains("Lightning") || key.Contains("Thunder") || key.Contains("Shock"))return "arc";
            if(key.Contains("Medic") || key.Contains("Heal") || key.Contains("Aid") || key.Contains("Regen") ||
               key.Contains("Cheer") || key.Contains("Idol") || key.Contains("Dancer"))return "bless";
            if(key.Contains("Fence") || key.Contains("Shield") || key.Contains("Tank") || key.Contains("BarricadeBuild"))return "ward";
            if(key.Contains("Repair") || key.Contains("QuickFix"))return "mend";
            if(key.Contains("Rapid") || key.Contains("Pierce") || key.Contains("Wind") || key.Contains("Bow") || key.Contains("Combo"))return "haste";
            if(key.Contains("Boom") || key.Contains("Explosion") || key.Contains("Blast") || key.Contains("Blood") || key.Contains("Dark"))return "rage";
            if(key.Contains("Illusion") || key.Contains("Magic") || key.Contains("Wiz") || key.Contains("Mage") ||
               key.Contains("Witch") || key.Contains("Shadow") || key.Contains("Angel") || key.Contains("Soul"))return "charge";
            return "rise";
        }

        public void Proc(BattleEvent e,Vector2 source,bool chosen,bool first)
        {
            if(!Enabled || string.IsNullOrEmpty(e.Key) || !DB.Skills.TryGetValue(e.Key,out var skill))return;
            string n=Affinity(e.Key);
            if(n=="arc" && chosen)Cue("thunder",source,.63f,e.Key,0,.42f);
            if(first && chosen)Cue("crown",source,.87f,e.Key);
            else Cue(n,source,chosen?.75f:.57f,e.Key,0,.29f);
            if(skill.TargetType=="Barricade")return;
            if(skill.TargetType=="HitTarget" && skill.ProjectileKey=="" && e.Key.Contains("Frost"))
                Cue("crystal",e.Pos+Vector2.up*.6f,.67f,e.Key);
        }
    }
}
