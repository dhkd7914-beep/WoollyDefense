import bpy
print(bpy.app.version_string,bpy.app.build_options.fluid)
o=bpy.context.active_object
mod=o.modifiers.new('Fluid','FLUID')
mod.fluid_type='DOMAIN'
ds=mod.domain_settings
ds.domain_type='LIQUID'
for f in (ds,):
    for p in f.bl_rna.properties:
        n=p.identifier
        if n.startswith(('simulation','cache','flip','particle','timesteps','mesh','resolution','surface','use_collis','time_','use_mesh','visco')):
            print(n,getattr(f,n),([x.identifier for x in p.enum_items] if p.type=='ENUM' else ''))
mod.fluid_type='FLOW'
fs=mod.flow_settings
fs.flow_type='LIQUID'
for p in fs.bl_rna.properties:
    n=p.identifier
    if n.startswith(('flow','use','subframe','velocity','surface','volume','particle','density')):
        print(n,getattr(fs,n),([x.identifier for x in p.enum_items] if p.type=='ENUM' else ''))
