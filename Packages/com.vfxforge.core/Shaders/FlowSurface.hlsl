// Shared fragment body. Host provides vfSheet, vfNormal, vfEye, material inputs
// and three texture macros. The matched stage has no post light or screen refraction.
float2 uv=vfSheet.xy;
float rim=abs(uv.y*2-1);
float drift=_Age*_Current;
float2 st=float2(uv.x*1.64-drift*.88,uv.y*.64+drift*.084);
float ed=TEX2D_E(st);
float a=TEX2D_A(st*float2(.68,1.62)+.24*ed+float2(.15*drift,0));
float b=TEX2D_B(st*float2(1.13,2.56)+float2(.23*ed,.13*a));
float c=TEX2D_A(uv*float2(.46,1.92)+float2(-.66*drift,ed*.24));
float pattern=(.42*a+.34*b+.24*ed);
float noise=(pattern-.5)*_Breakup;
float serration=1-rim+.021+noise*(.1+.91*rim)+.067*sin(uv.x*43+ed*11+_Age*7)*_Breakup;
float body=smoothstep(-.038,.028,serration);
float fade=vfSheet.z;
float holes=smoothstep(-.035,.042,.626-pattern+(1-rim)*.11+(.49-c)*.45+(1-_Breakup)*.28+.10*fade);
float lace=saturate((1-smoothstep(.016,.14,abs(serration)))+.63*(1-holes)+vfSheet.w);
float3 v=vfEye;
float3 n=normalize(vfNormal+float3(c-.5,a-.5,b-.5)*.86);
float f=pow(saturate(1-abs(dot(n,v))),3.8);
float3 r=reflect(-v,n);
float wave=saturate(.36+.57*r.y+.62*noise);
float shine=pow(saturate(dot(r,normalize(float3(-.39,.72,-.5)))),26);
float glint=pow(saturate(1-abs(r.y-.31-.25*ed)),14);
float foam=saturate(lace*(.61+.76*b)+smoothstep(.59,.74,pattern)*.65)*_Froth;
bool closed=vfSheet.w<-.5;
bool crown=vfSheet.w>1.65;
if(closed)
{
    body=1;
    holes=1;
    foam=saturate(-1-vfSheet.w+f*.48+smoothstep(.50,.7,pattern)*.24)*_Froth;
}
float3 color=lerp(_Deep.rgb,_Shallow.rgb,wave*.79+.17);
color+=float3(.12,.21,.29)*(f+glint*.68);
color=lerp(color,float3(.71,.92,1.02),saturate(foam));
color+=(.24+.72*foam)*glint*.64+shine*1.38+_Flash*.13;
#ifndef VF_FLOW_CAPTURE
float3 d=i.ws-_DuelPoint.xyz;
float caustic=saturate(1-dot(d,d)/max(.001,_DuelPoint.w*_DuelPoint.w));
color+=_DuelGlow.rgb*_DuelGlow.w*(caustic*caustic)*(.32+foam*.45);
#endif
float alpha=saturate(fade*body*holes*(.46+f*.32+foam*.53+.24*wave));
if(closed)alpha=fade*saturate(.81+foam*.39);
if(_Water>.001 && !crown)
{
    // The film has a coloured core, a refracted view through thin spots
    // and a separate band of air at the lip. There is no spray emitter.
    float2 stretch=uv*float2(1.04,.64)+float2(-drift*.22,.03*drift);
    float broad=TEX2D_A(stretch*.67);
    float2 field=stretch+float2(.108*broad,-.064*broad);
    float h=TEX2D_A(field);
    float hx=TEX2D_A(field+float2(.008,0))-TEX2D_A(field-float2(.008,0));
    float hy=TEX2D_A(field+float2(0,.008))-TEX2D_A(field-float2(0,.008));
    float glimmer=TEX2D_E(field*.84+float2(.08*drift,-.041*drift));
    float cells=TEX2D_B(field*float2(1.53,1.13)+float2(.09*h,.062*broad));
    float3 normal=SafeNormalize(vfNormal);
    normal*=dot(normal,v)<0?-1:1;
    float3 axis=SafeNormalize(cross(abs(normal.y)>.95?float3(1,0,0):float3(0,1,0),normal));
    float3 micro=SafeNormalize(normal+_Chop*(hx*axis+hy*cross(normal,axis))*.76);
    float nv=abs(dot(micro,v));
    float3 refl=reflect(-v,micro);
    float fresnel=.0204+.9796*pow(saturate(1-nv),5);
    float lip=closed ? .15 : smoothstep(.44,.99,rim);
    float weight=closed ? saturate(-1-vfSheet.w) : saturate(vfSheet.w);
    float depth=lerp(.87,.23,lip)*(.63+.57*broad+.31*h)*_Density;
    float3 trans=exp(-float3(1.85,.67,.42)*depth/(.55+.45*nv));
    float3 seeThrough=_Deep.rgb*.46;
#ifndef VF_FLOW_CAPTURE
    if(_Refraction>.001 && _CameraOpaqueTexture_TexelSize.z>8)
    {
        float2 pixel=GetNormalizedScreenSpaceUV(i.p);
        float2 bend=TransformWorldToViewDir(micro).xy*(.0035+.014*depth)*_Refraction;
        float margin=min(min(pixel.x,1-pixel.x),min(pixel.y,1-pixel.y));
        seeThrough=SampleSceneColor(saturate(pixel+bend*smoothstep(.006,.043,margin)));
    }
#endif
    float silver=pow(saturate(1-abs(refl.y-.19-.12*h)),lerp(48,6,_Roughness));
    float sun=pow(saturate(dot(refl,normalize(float3(-.39,.72,-.5)))),lerp(244,12,_Roughness));
    float3 sky=lerp(float3(.015,.025,.06),float3(.46,.75,1.12),smoothstep(-.05,.93,refl.y));
    float3 scatter=lerp(_Deep.rgb,_Shallow.rgb,saturate(.17+.51*broad+.23*glimmer-.21*depth));
    float3 film=seeThrough*trans+scatter*(1-trans)*1.38;
    film+=_Shallow.rgb*depth*(.047+.46*pow(glimmer,4))*(.32+.68*h);
    film=lerp(film,sky+silver*1.32,fresnel);
    film+=sun*2.9+silver*.11;
    float stress=lip*.72+(1-fade)*.23+.18*glimmer+weight*.66;
    float edges=1-rim+.066+(.43*(h-.5)+.39*(broad-.5)+.51*(cells-.34))*_Breakup;
    float tension=closed?1:smoothstep(-.022,.041,edges);
    float tear=closed?1:smoothstep(.006,.075,.72-cells+.16*h-.28*stress+.32*(1-_Breakup));
    float air=smoothstep(.39,.82,cells+.36*stress+.13*glimmer);
    float froth=saturate(_Froth*(air*(.25+.69*stress)+.61*(1-tear)+.32*weight+.28*lip*(1-h)));
    film=lerp(film,_FoamTint.rgb*(.65+glimmer*.52),froth);
    float shock=_Flash*_Flash;
    film+=_FoamTint.rgb*shock*(.24+.47*glimmer+.31*froth);
#ifndef VF_FLOW_CAPTURE
    film+=_DuelGlow.rgb*_DuelGlow.w*(caustic*caustic)*(.36+froth*.45);
#endif
    float visibility=fade*tension*lerp(tear,1,shock*.55)*saturate(.49+.35*depth+.31*fresnel+.6*froth+.34*shock);
    color=lerp(color,film,_Water);
    alpha=lerp(alpha,visibility,_Water);
}
if(crown)
{
    float part=round(vfSheet.w-2);
    float3 bodyColor=lerp(_Deep.rgb*.57,_Shallow.rgb*.94,saturate(wave+noise+.22*f));
    if(part==3 || part==5 || part==7) bodyColor=lerp(_Shallow.rgb,float3(.85,1.02,1.1),.34+.55*wave);
    if(part==4)bodyColor=float3(.002,.011,.023);
    if(part==8)bodyColor=float3(1.83,1.17,.28);
    color=bodyColor+(.16*glint+.34*shine+.12*f)*(part==4?.12:1);
    alpha=fade;
}
if(_Finish>.5 && _Finish<1.5) color=.76;
else if(_Finish>1.5 && _Finish<2.5) color=dot(color,float3(.21,.72,.07));
else if(_Finish>2.5) color=lerp(lerp(_Deep.rgb,_Shallow.rgb,step(.51,wave+f*.2)),float3(.91,.985,1),step(.69,foam+glint*.3));
