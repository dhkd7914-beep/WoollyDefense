using System;
using System.Collections.Generic;
using UnityEditor;

namespace VfxForge.Editor
{
    /// [VfxLayerKind] 붙은 형식을 모두 찾는다. 같은 id가 둘이면 패키지 밖(게임) 것이 이긴다.
    public class KindRegistry
    {
        readonly Dictionary<string, IVfxLayerKind> kinds = new Dictionary<string, IVfxLayerKind>();

        public IEnumerable<string> Ids => kinds.Keys;

        public bool TryGet(string id, out IVfxLayerKind k) => kinds.TryGetValue(id ?? "", out k);

        public static KindRegistry Load()
        {
            var r = new KindRegistry();
            var own = typeof(KindRegistry).Assembly;
            foreach (var t in TypeCache.GetTypesWithAttribute<VfxLayerKindAttribute>())
            {
                if (t.IsAbstract || !typeof(IVfxLayerKind).IsAssignableFrom(t)) continue;
                var a = (VfxLayerKindAttribute)Attribute.GetCustomAttribute(t, typeof(VfxLayerKindAttribute));
                if (r.kinds.ContainsKey(a.Id) && t.Assembly == own) continue;
                r.kinds[a.Id] = (IVfxLayerKind)Activator.CreateInstance(t);
            }
            return r;
        }
    }
}
