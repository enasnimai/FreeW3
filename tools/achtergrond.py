# Tekent de standaardachtergrond van de startpagina (TransparentBrowser/start/achtergrond.jpg).
# Nodig: pip install cairocffi numpy opencv-python-headless
import cairocffi as c, numpy as np, math
W,H=1920,949; HZ=560
r=np.random.default_rng(31)
s=c.ImageSurface(c.FORMAT_RGB24,W,H); x=c.Context(s)
def hx(h,a=1): return tuple(int(h[i:i+2],16)/255 for i in(0,2,4))+(a,)
def lin(y0,y1,st):
    g=c.LinearGradient(0,y0,0,y1)
    for o,h,*a in st: g.add_color_stop_rgba(o,*hx(h,*a))
    return g
x.set_source(lin(0,HZ,[(0,'123a78'),(.45,'2f74bd'),(.8,'8fc3e8'),(1,'d9ecf5')])); x.paint()
def ridge(base,amp,rough,seed):
    q=np.random.default_rng(seed); n=1; p=np.array([q.uniform(-.2,.2),q.uniform(-.2,.2)]); a=1.
    while len(p)<W+1:
        m=(p[:-1]+p[1:])/2+q.uniform(-1,1,len(p)-1)*a; o=np.empty(len(p)+len(m)); o[::2]=p; o[1::2]=m; p=o; a*=rough
    p=np.interp(np.arange(W+1),np.linspace(0,W,len(p)),p); return base-amp*(p-p.min())/(p.max()-p.min())
def shape(y,bot):
    x.move_to(0,bot); [x.line_to(i,v) for i,v in enumerate(y)]; x.line_to(W,bot); x.close_path()
def clouds():
    for _ in range(46):
        cx,cy,rw=r.uniform(-100,W+100),r.uniform(60,300),r.uniform(120,420); x.save(); x.translate(cx,cy); x.scale(1,.09); g=c.RadialGradient(0,0,0,0,0,rw); g.add_color_stop_rgba(0,1,1,1,.17); g.add_color_stop_rgba(1,1,1,1,0); x.set_source(g); x.arc(0,0,rw,0,7); x.fill(); x.restore()
clouds()
def mountain(seed,base,amp,rough,top,low,snow):
    y=ridge(base,amp,rough,seed); shape(y,HZ+4); x.set_source(lin(y.min(),HZ,[(0,top),(1,low)])); x.fill()
    if snow:
        # Rots en sneeuw uit een berekend reliëf: licht van links, sneeuw tot een grillige grens.
        import cv2
        q=np.random.default_rng(seed+9); h=np.zeros((H,W),np.float32); f=1.
        for k in (90,45,22,11,5):
            o=cv2.GaussianBlur(q.normal(0,1,(H,W)).astype(np.float32),(0,0),sigmaX=k*.62,sigmaY=k*1.5); h+=o/o.std()*f; f*=.62
        M=cv2.warpAffine(h,np.float32([[1,.35,-150],[0,1,0]]),(W,H),borderMode=cv2.BORDER_REFLECT); M2=cv2.warpAffine(np.roll(h[:,::-1],613,1).copy(),np.float32([[1,-.35,150],[0,1,0]]),(W,H),borderMode=cv2.BORDER_REFLECT)
        h=np.maximum(M,M2); h/=h.std(); sh=cv2.GaussianBlur(np.gradient(h,axis=1),(0,0),1.1); sh=np.clip(sh/sh.std(),-2.2,2.2)
        s.flush(); buf=np.ndarray((H,W,4),np.uint8,s.get_data()); Y=np.arange(H)[:,None].astype(np.float32); yy=np.asarray(y[:W],np.float32)[None,:]
        inside=np.clip(Y-yy+.5,0,1)*(Y<HZ); lim=y.min()+amp*snow; t=np.clip((lim-Y)/(amp*.30)+.42*h+.1,0,1); t=t*t*(3-2*t)
        fade=np.clip((HZ-Y)/(amp*.8),.15,1)[:, :]; img=buf[:,:,:3].astype(np.float32); rock=img*(1+.085*sh*fade)[:,:,None]
        white=np.stack([250+7*sh,243+13*sh,232+20*sh],2); mix=(t*.94)[:,:,None]; new=rock*(1-mix)+np.clip(white,120,255)*mix
        buf[:,:,:3]=np.clip(img*(1-inside[:,:,None])+new*inside[:,:,None],0,255).astype(np.uint8); s.mark_dirty()
    x.set_source(lin(HZ-130,HZ,[(0,'cfe6f3',0),(1,'cfe6f3',.5)])); shape(y,HZ+4); x.fill()
mountain(4,HZ-45,240,.56,'7fa6cb','a9c9e0',.55); mountain(12,HZ-20,255,.54,'3f6a97','7ba3c4',.42); mountain(23,HZ,150,.5,'27506f','4a7a93',0)
def trees(base,h0,h1,col,step,seed):
    q=np.random.default_rng(seed); env=ridge(0,1,.55,seed+1); env=(env-env.min())/(env.max()-env.min())
    cx=-20.
    while cx<W+20:
        e=env[int(min(max(cx,0),W))]; h=(h0+(h1-h0)*e)*q.uniform(.75,1.12); w=h*q.uniform(.26,.34); k=q.uniform(.82,1.18); R,G,B,_=hx(col); x.set_source_rgba(min(R*k,1),min(G*k,1),min(B*k,1),1)
        n=7
        for j in range(n):
            t=j/n; yy=base-h+h*t; ww=w*(t+.22)/1.1
            x.move_to(cx,yy-h*.03); x.line_to(cx+ww,yy+h/n*1.35); x.line_to(cx-ww,yy+h/n*1.35); x.close_path(); x.fill()
        cx+=step*q.uniform(.5,1.2)
trees(HZ+2,26,74,'2d5c57',13,40); trees(HZ+4,34,120,'16403f',17,55)
a=np.ndarray((H,W,4),np.uint8,s.get_data()).astype(np.float32)[:,:,:3].copy()
# Water: gespiegeld, golvend, donkerder naar onder.
out=a.copy(); yy=np.arange(H-HZ)
for d in yy:
    f=d/(H-HZ); src=HZ-1-int(d*1.42+ (2+8*f)*math.sin(d*.9/(1+3*f))+r.normal(0,1.2*f)); src=min(max(src,0),HZ-1)
    sh=int(round((1+9*f)*math.sin(d*.35)+r.normal(0,1+2*f))); row=np.roll(a[src],sh,0)
    tint=np.array([0x8a,0x4a,0x12],np.float32); m=.24+.42*f; out[HZ+d]=row*(1-m)+tint*m
# Rimpels.
g=r.normal(0,1,(H-HZ,W)).astype(np.float32)
import cv2
g=cv2.GaussianBlur(g,(0,0),sigmaX=26,sigmaY=.9); g/=g.std(); f=np.linspace(.15,1,H-HZ)[:,None]; out[HZ:]+=(g*5*f)[:,:,None]
out[HZ-1:HZ+2]=out[HZ-1:HZ+2]*.6+np.array([235,215,190])*.4
out[:HZ]+=r.normal(0,1.0,(HZ,W,1)); out=cv2.GaussianBlur(np.clip(out,0,255).astype(np.uint8),(0,0),.6)
cv2.imwrite('TransparentBrowser/start/achtergrond.jpg',out,[cv2.IMWRITE_JPEG_QUALITY,88])
