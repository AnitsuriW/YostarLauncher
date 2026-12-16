"""Offline recognition. Only inspect the region where a second title could overlap."""
import sys
from pathlib import Path
import cv2 as cv
import numpy as np

cv.setNumThreads(1)
sift = cv.SIFT_create(contrastThreshold=.015)

def read(path):
    return cv.imdecode(np.fromfile(path, np.uint8), cv.IMREAD_UNCHANGED)

def features(image):
    return sift.detectAndCompute(image, None)

def references(logo):
    alpha = logo[:, :, 3].astype(np.float32) / 255
    gray = cv.cvtColor(logo, cv.COLOR_BGRA2GRAY)
    for matte in (45, 215):
        sample = (gray * alpha + matte * (1-alpha)).astype(np.uint8)
        yield features(cv.copyMakeBorder(sample, 6,6,6,6,cv.BORDER_CONSTANT,value=matte))

def evidence(ref, scene):
    keys, desc = ref
    targets, vectors = scene
    if desc is None or vectors is None or len(vectors)<2:
        return 0
    pairs = [a for a,b in cv.BFMatcher().knnMatch(desc,vectors,k=2) if a.distance < .78*b.distance]
    if len(pairs)<3:
        return 0
    src = np.float32([keys[m.queryIdx].pt for m in pairs])
    dst = np.float32([targets[m.trainIdx].pt for m in pairs])
    matrix, mask = cv.estimateAffinePartial2D(src,dst,ransacReprojThreshold=3)
    if matrix is None:
        return 0
    scale, rotation = matrix[0,:2]
    if scale < .12 or scale > 6 or abs(rotation) > scale*.35:
        return 0
    points = np.unique(np.round(dst[mask.ravel()!=0]),axis=0)
    if len(points)<3 or np.ptp(points,axis=0).max()<15:
        return 0
    return len(points)

def classify(logo, background):
    if background is None or logo is None:
        return 'uncertain'
    h,w = background.shape[:2]
    if min(h,w)<100:
        return 'uncertain'
    corner = background[:round(h*.32),:round(w*.34)]
    gray = cv.cvtColor(corner,cv.COLOR_BGR2GRAY) if corner.ndim==3 else corner
    gray = cv.resize(gray,(435,235),interpolation=cv.INTER_AREA)
    scene = features(gray)
    # Restrict the reference size for large originals, leaving the displayed artwork untouched.
    scale = min(1., 320/logo.shape[1], 150/logo.shape[0])
    if scale < 1:
        logo = cv.resize(logo,None,fx=scale,fy=scale,interpolation=cv.INTER_AREA)
    score = max(evidence(ref,scene) for ref in references(logo))
    if score>=6:
        return 'present'
    if score>=3:
        return 'uncertain'
    return 'absent'

if __name__=='__main__':
    print(classify(read(Path(sys.argv[1])),read(Path(sys.argv[2]))))
