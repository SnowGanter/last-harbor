"""Makes back.jpg and waystone.ico out of source/background.png and source/icon.png. Both were drawn for this project by Krea 2 from
a written description, without any picture as a model. The build itself only takes the finished files. python make.py (needs Pillow and NumPy)"""
from pathlib import Path
import numpy as np
from PIL import Image,ImageDraw,ImageFilter,ImageEnhance
O=Path(__file__).resolve().parent;W,H=1470,900
i=Image.open(O/'source/background.png').convert('RGB');w=round(i.height*W/H);x=max(0,(i.width-w)//2);i=i.crop((x,0,min(i.width,x+w),i.height)).resize((W,H),Image.LANCZOS)
y,x=np.mgrid[0:H,0:W];x=x/W;y=y/H;s=lambda t:np.clip(t,0,1)**2*(3-2*np.clip(t,0,1))
k=(1-.34*s((.66-x)/.5))*(1-.34*s((y-.72)/.22))       # a little quieter under the tabs, the words and the bar
a=np.asarray(i,float)*k[...,None];Image.fromarray(np.clip(a,0,255).astype('uint8')).save(O/'back.jpg',quality=90,optimize=True)
m=Image.open(O/'source/icon.png').convert('RGB')
def tile(n):
    big=n>48;q=m.crop((92,20,932,860) if big else (192,190,832,830) if n>24 else (262,262,762,762)).resize((n*4,n*4),Image.LANCZOS)   # the smaller, the closer to the sign
    if not big:q=ImageEnhance.Contrast(ImageEnhance.Brightness(q).enhance(1.12)).enhance(1.25)
    else:q=ImageEnhance.Contrast(ImageEnhance.Brightness(q).enhance(1.18)).enhance(1.12)
    q=q.resize((n,n),Image.LANCZOS)
    if not big:q=q.filter(ImageFilter.UnsharpMask(.6,90,0))
    c=Image.new('L',(n*4,n*4));ImageDraw.Draw(c).rounded_rectangle((0,0,n*4-1,n*4-1),n*4*.18,fill=255);q=q.convert('RGBA');q.putalpha(c.resize((n,n),Image.LANCZOS));return q
S=(256,128,64,48,32,24,20,16);t=[tile(n) for n in S];t[0].save(O/'waystone.ico',sizes=[(n,n) for n in S],append_images=t[1:])
