"""Separate export geometry, sampling indicators and orientation from content edits."""
from __future__ import annotations

from collections import defaultdict
import math
import re
import numpy as np

# Invalidate automatically reused snapshots when the interpretation rules change.
PROOF_REVISION = 4
BOXES = ("MediaBox","CropBox","TrimBox","BleedBox","ArtBox")
ANGLE = re.compile("旋转|转正|摆正|扶正|调正|矫正|校正角度|转动|转向|倾斜")


def consolidate_boxes(result):
    """Combine only identical, subpixel frame changes on every matched sheet.

    Larger or isolated trim/bleed changes must remain visible on the affected page.
    The strict print modes never call this function.
    """
    pages = result["pages"]
    if len(pages)<3 or any(not p.get("old_page") or not p.get("new_page") for p in pages):
        return
    by_geometry=defaultdict(lambda:defaultdict(set))
    for p in pages:
        for c in p["changes"]:
            if c["kind"]!="印前" or c["title"].split()[-1] not in BOXES:
                continue
            a,b=c.get("before"),c.get("after")
            if not isinstance(a,list) or not isinstance(b,list) or len(a)!=4 or len(b)!=4:
                continue
            limit=min(.24,72.0/p.get("dpi",300))
            if max(abs(x-y) for x,y in zip(a,b))<=limit+1e-6:
                by_geometry[tuple(a),tuple(b)][c["title"]].add(p["old_page"])
    for (a,b),items in by_geometry.items():
        names=sorted(name for name,keys in items.items() if len(keys)==len(pages))
        if not names:
            continue
        def describe(box):
            x,y,r,t=box
            return "%g × %g pt，原点 (%g, %g)"%(r-x,t-y,x,y)
        result["document_changes"].append({
            "kind":"印前","title":"全套页面框轻微变化 · %d 页 · %s"%
                (len(pages)," / ".join(k.split()[-1] for k in names)),
            "before":describe(a),"after":describe(b),"boxes":names,"corners":[a,b],
            "pages":[p["old_page"] for p in pages],"bbox":None})
        for page in pages:
            page["changes"]=[c for c in page["changes"] if not (c["kind"]=="印前" and c["title"] in names)]


def sampling_edge(old,new,box,pixels):
    """Tiny high-contrast edge residuals on a neutral, flat field.

    Require matching dark strokes in BOTH directions. Do not discard small ink
    additions or recolouring purely because their bounding box is small.
    """
    import cv2
    x,y,r,b=box
    if pixels>400 or (r-x)*(b-y)>30000 or min(r-x,b-y)<10:
        return False
    a,c=old[y:b,x:r],new[y:b,x:r]
    combined=np.vstack((a,c))
    paper=float(np.percentile(combined.min(axis=2),88))
    if paper<185 or (np.abs(combined.astype(np.int16)-int(paper)).max(axis=2)<10).mean()<.31:
        return False
    # Require near-identical local structure at a displacement of at most 1 pixel.
    ga,gb=[cv2.GaussianBlur(cv2.cvtColor(v,cv2.COLOR_RGB2GRAY),(0,0),1.25) for v in (a,c)]
    if min(ga.std(),gb.std())<24 or cv2.matchTemplate(ga,gb[1:-1,1:-1],cv2.TM_CCOEFF_NORMED).max()<.94:
        return False
    kernel=np.ones((5,5),np.uint8)
    for contrast in (40,50):
        ma,mb=[(im.min(axis=2)<paper-contrast).astype(np.uint8) for im in (a,c)]
        if min(ma.sum(),mb.sum())<50:
            return False
        if np.any((cv2.dilate(ma,kernel)==0)&(mb>0)) or np.any((cv2.dilate(mb,kernel)==0)&(ma>0)):
            return False
    # A colour edit to an otherwise matching outline is meaningful. JPEG
    # chroma subsampling can soften narrow saturated strokes while keeping
    # both the dominant channel and mean ink colour almost unchanged.
    if np.abs(a.mean(axis=(0,1))-c.mean(axis=(0,1))).max()>8:
        return False
    for im,other in ((a,c),(c,a)):
        chroma=im.astype(np.int16)-im.min(axis=2,keepdims=True)
        alternative=other.astype(np.int16)-other.min(axis=2,keepdims=True)
        supported=cv2.dilate(alternative,kernel)
        if np.any(((chroma-supported>55)&(supported<.6*chroma)).sum(axis=(0,1))>=4):
            return False
    return True


def stroke_shift(a, b):
    """Estimate a small translation of bright fine strokes over a photo.

    Never align the original evidence. A match only nominates a region for
    cross-page verification, never dismisses a difference on its own.
    """
    import cv2
    if min(a.shape[:2]) < 24 or a.shape != b.shape or a.shape[0]*a.shape[1]>32000:
        return None
    left,right = [cv2.GaussianBlur(im,(0,0),.8) for im in (a,b)]
    if np.abs(left.mean((0,1))-right.mean((0,1))).max()>4:
        return None
    def bright(im):
        light=im.min(axis=2)
        high=cv2.subtract(light,cv2.GaussianBlur(light,(0,0),3.))
        return np.minimum(cv2.subtract(light,158),high).clip(0,80)
    u,v=bright(left),bright(right)
    # Search wider than the acceptance range so larger moves cannot be
    # mistaken for a match that simply hit the edge of the search window.
    core=u[4:-4,4:-4]
    if (core>16).sum()<100:
        return None
    match=cv2.matchTemplate(v,core,cv2.TM_CCORR_NORMED)
    _,score,_,(x,y)=cv2.minMaxLoc(match)
    dx,dy=x-4,y-4
    if not 1<=dx*dx+dy*dy<=5 or score<.82:
        return None
    other=v[y:y+core.shape[0],x:x+core.shape[1]]
    if (other>16).sum()<100:
        return None
    # Require reciprocal stroke support. Reject a new/missing glyph, a
    # dot, or a new colour, even if most of the word still matches.
    small=np.ones((3,3),np.uint8)
    for src,dst in ((core,other),(other,core)):
        loss=cv2.subtract(src,cv2.dilate(dst,small))
        if loss.max()>44 or (loss>30).sum()>2:
            return None
    kernel=np.ones((5,5),np.uint8)
    for src,dst in ((left,right),(right,left)):
        extra=cv2.subtract(src,cv2.dilate(dst,kernel))
        missing=cv2.subtract(cv2.erode(dst,kernel),src)
        if cv2.max(extra,missing)[5:-5,5:-5].max()>60:
            return None
    return {"dx":dx,"dy":dy,"similarity":round(score,4)}


def group_stroke_shifts(pages, shared, plan):
    """Group supported shifts by position and direction, never by page number."""
    bands=[]
    for p in pages:
        for c in p["changes"]:
            shift=c.pop("_stroke",None)
            if not shift or c.get("common") or plan.get(p["old_page"],{}).get("locked"):
                continue
            x,y,r,b=c["bbox"]
            dx,dy=shift["dx"],shift["dy"]
            size=p["width"],p["height"]
            axis=1 if abs(dy)>=abs(dx) else 0
            across,along=((x+r)/2,(y+b)/2) if axis else ((y+b)/2,(x+r)/2)
            key=(size,axis,(dx,dy)[axis]>0)
            for band in bands:
                if key!=band["key"]:
                    continue
                points=band["points"]
                # Bound the entire band, not only neighbours in a chain.
                if all(abs(across-u)<=.2*min(size) and abs(along-v)<=.05*min(size)
                       and abs(dx-i)<=1 and abs(dy-j)<=1 for u,v,i,j in points):
                    break
            else:
                band={"key":key,"points":[],"items":[]}
                bands.append(band)
            band["points"].append((across,along,dx,dy))
            band["items"].append((p["old_page"],c,shift))
    for band in bands:
        hits=band["items"]
        numbers=sorted({n for n,_,_ in hits})
        if len(numbers)<max(3,math.ceil(.08*len(pages))):
            continue
        _,axis,positive=band["key"]
        direction=(("左","右"),("上","下"))[axis][positive]
        steps=[abs(pt[2+axis]) for pt in band["points"]]
        distance=str(min(steps)) if min(steps)==max(steps) else "%d–%d"%(min(steps),max(steps))
        label="浅色笔画向%s约 %s px"%(direction,distance)
        sample,ref,_=max(hits,key=lambda hit:hit[1]["pixels"])
        shared.append({"pages":numbers,"bbox":ref["bbox"],"sample":sample,
                       "kind":"stroke_shift","label":label,"count":len(hits)})
        for _,c,shift in hits:
            c["common"]=len(shared)
            c["stroke_shift"]=shift
            c["title"]="共性 %d · %s"%(len(shared),label)


def classify_sampling(page,a,b):
    """Move probable rasterisation effects to the evidence appendix, never delete them."""
    old,new=page.get("source_sizes",(None,None))
    if not old or not new or not all(old+new):
        return
    ratio=old[0]/new[0]
    if .9<ratio<1.1 or abs(old[1]/new[1]/ratio-1)>.002:
        return
    first,last=np.asarray(a),np.asarray(b)
    keep=[]
    for c in page["changes"]:
        if c["kind"]=="画面" and sampling_edge(first,last,c["bbox"],c["pixels"]):
            page.setdefault("sampling",[]).append({"bbox":c["bbox"],"pixels":c["pixels"]})
        else:
            if c["kind"]=="画面" and c["pixels"]<=400:
                x,y,r,t=c["bbox"]
                estimate=stroke_shift(first[y:t,x:r],last[y:t,x:r])
                if estimate:
                    c["_stroke"]=estimate
            keep.append(c)
    page["changes"]=keep


def measure_brightness(page, a, b, row):
    """Measure warm midtones, not face identity or the quality of a retouch."""
    if not row or row.get("locked") or not re.search("肤色|皮肤|脸部|面部",row["note"]):
        return
    if not re.search("提亮|调白|亮一些|白一些|变白|美白|稍白|调亮",row["note"]):
        return
    import cv2
    candidates=[]
    for c in page["changes"]:
        if c["kind"]!="画面" or c.get("_stroke") or not c.get("bbox"):
            continue
        x,y,r,t=c["bbox"]
        if (r-x)*(t-y)>a.width*a.height*.18 or min(r-x,t-y)<32:
            continue
        left,right=[cv2.GaussianBlur(np.asarray(im.crop(c["bbox"])), (0,0), 3.) for im in (a,b)]
        g,h=[cv2.cvtColor(im,cv2.COLOR_RGB2GRAY).astype(np.int16) for im in (left,right)]
        red,green,blue=cv2.split(left.astype(np.int16))
        mask=(red-blue>16)&(red>green)&(g>120)&(g<236)
        count=int(mask.sum())
        if count<500 or count<mask.size*.15:
            continue
        changes=(h-g)[mask]
        low,med,high=np.percentile(changes,[25,50,75])
        if high-low>25:
            continue
        candidates.append({"bbox":c["bbox"],"count":count,"median":float(med),
                           "brighter_fraction":round(float((changes>0).mean()),3)})
    if candidates:
        # In a portrait the hands can occupy as much area as the face.
        # Prefer the upper of comparably well-supported samples, and keep
        # the exact sample bounds. This is not a face detector.
        largest=max(item["count"] for item in candidates)
        page["tone"]=min((item for item in candidates if item["count"]>=largest*.65),
                         key=lambda item:item["bbox"][1])


def measure_angle(page,a,b,diff,row):
    """Fit the changed texture, excluding stable sheet edges and unrelated background."""
    if not row or row.get("locked") or not ANGLE.search(row["note"]):
        return
    import cv2
    regions=[c for c in page["changes"] if c["kind"]=="画面" and c.get("bbox")]
    if not regions or not hasattr(cv2,"SIFT_create"):
        return
    c=max(regions,key=lambda item:item["pixels"])
    w,h=a.size
    x,y,r,t=c["bbox"]
    pad=max(8,(round(min(w,h)*.45)-min(r-x,t-y))//2)
    box=(max(0,x-pad),max(0,y-pad),min(w,r+pad),min(h,t+pad))
    left,right=[np.asarray(im.crop(box).convert("L")) for im in (a,b)]
    mask=(np.asarray(diff.crop(box))==[230,38,95]).all(axis=2).astype(np.uint8)
    mask=cv2.dilate(mask,np.ones((43,43),np.uint8))
    if max(left.shape)>1500:
        factor=1500/max(left.shape)
        left,right,mask=[cv2.resize(v,None,fx=factor,fy=factor,interpolation=cv2.INTER_AREA) for v in (left,right,mask)]
    sift=cv2.SIFT_create(nfeatures=2000,contrastThreshold=.022)
    k1,d1=sift.detectAndCompute(left,mask)
    k2,d2=sift.detectAndCompute(right,None)
    if d1 is None or d2 is None or min(len(d1),len(d2))<20:
        return
    pairs=cv2.BFMatcher().knnMatch(d1,d2,k=2)
    good=[m for m,n in pairs if m.distance<.74*n.distance]
    if len(good)<20:
        return
    src=np.float32([k1[m.queryIdx].pt for m in good])
    dest=np.float32([k2[m.trainIdx].pt for m in good])
    mat,inliers=cv2.estimateAffinePartial2D(src,dest,ransacReprojThreshold=1.6)
    if mat is None or inliers.sum()<max(20,len(good)*.37):
        return
    pts=src[inliers.ravel()>0]
    if min(np.ptp(pts,axis=0))<.08*min(left.shape):
        return
    angle=math.degrees(math.atan2(mat[1,0],mat[0,0]))
    page["orientation"]={"degrees":round(angle,3),"inliers":int(inliers.sum()),"bbox":box}
    if abs(angle)>=.3:
        c["title"]="局部特征%s旋转约 %.1f°"%("顺时针" if angle>0 else "逆时针",abs(angle))
        c["motion"]={"angle":round(angle,3),"scale":round(float(np.linalg.norm(mat[:,0])),4),
                     "inliers":int(inliers.sum())}

