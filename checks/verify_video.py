"""Independent FFmpeg MP4 decoding: frame count, timestamps, dimensions and known fixture colors."""
from pathlib import Path
import json, sys, subprocess, re
from fractions import Fraction
import numpy as np

root=Path(sys.argv[1]); encoder=str(Path(sys.argv[2]).resolve())
data=json.loads((root/'verification.local.json').read_text(encoding='utf-8-sig'))
assert data['Passed']
results=[]
for rec in data['Records']:
    cmd=[encoder,'-hide_banner','-loglevel','error','-i',rec['OutputPath'],'-map','0:v:0','-f','framehash','-hash','sha256','pipe:1']
    probe=subprocess.run(cmd,capture_output=True,check=True).stdout.decode()
    tb=Fraction(re.search(r'#tb 0: (\d+/\d+)',probe)[1])
    dims=re.search(r'#dimensions 0: (\d+)x(\d+)',probe)
    assert (int(dims[1]),int(dims[2]))==(rec['Width'],rec['Height'])
    frames=[line.split(',') for line in probe.splitlines() if line and not line.startswith('#')]
    assert len(frames)==rec['Frames'],rec['Label']
    pts=[int(f[2]) for f in frames]
    assert pts[0]==0 and all(b>a for a,b in zip(pts,pts[1:]))
    duration=float((pts[-1]+int(frames[-1][3]))*tb)
    expected=rec['Frames']/rec['Fps']
    assert abs(duration-expected)<max(.002,expected*.0001),(rec['Label'],duration,expected)
    row=dict(label=rec['Label'],frames=len(frames),duration_seconds=duration,dimensions=[rec['Width'],rec['Height']],passed=True)
    if rec['Label'] in {'rgb','gray','odd','j2k'}:
        raw=subprocess.run([encoder,'-hide_banner','-loglevel','error','-i',rec['OutputPath'],'-f','rawvideo','-pix_fmt','bgra','pipe:1'],capture_output=True,check=True).stdout
        w,h=(127,95) if rec['Label']=='odd' else (128,96)
        decoded=np.frombuffer(raw,np.uint8).reshape(rec['Frames'],rec['Height'],rec['Width'],4)[:,:h,:w,:3]
        original=np.frombuffer((root/(rec['Label']+'.expected.bgra')).read_bytes(),np.uint8).reshape(rec['Frames'],h,w,4)[:,:,:,:3]
        mean=float(np.abs(decoded.astype(float)-original).mean())
        assert mean<6,(rec['Label'],mean)
        if rec['Label'] in {'rgb','odd','j2k'}:
            # Independently reconstruct the generated source colors; BGRA has red at channel 2.
            f,y,x=np.indices((rec['Frames'],h,w))
            known=np.stack([y*255//h,x*255//w,f*17],axis=-1).astype(np.uint8)
            assert np.array_equal(original,known),rec['Label']+' source color order'
            assert float(np.abs(decoded.astype(float)-known).mean())<6
        row['mean_absolute_8bit_error']=mean
    results.append(row)
(root/'independent-video-verification.json').write_text(json.dumps(dict(passed=True,files=len(results),frames=sum(r['frames'] for r in results),results=results),indent=2))
print(json.dumps(dict(passed=True,files=len(results),frames=sum(r['frames'] for r in results))))
