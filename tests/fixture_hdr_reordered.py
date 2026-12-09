import sys, json, subprocess, hashlib, struct
from pathlib import Path
ffprobe, source, target, injected = sys.argv[1:]
p = subprocess.run([ffprobe, "-v", "error", "-select_streams", "v:0", "-show_packets", "-show_data_hash", "sha256", "-show_entries", "packet=pos,size,pts,dts,data_hash", "-of", "json", source], capture_output=True, check=True)
packets=json.loads(p.stdout)["packets"]
data=bytearray(Path(source).read_bytes())
pts=sorted(int(p["pts"]) for p in packets)
assert len(set(b-a for a,b in zip(pts,pts[1:])))>1, "Fixture is not VFR"
assert [int(p["pts"]) for p in packets]!=pts, "Fixture is not reordered"
# Reuse a known valid HDR10+ SEI NAL from the earlier synthetic fixture.
import re
raw=Path(injected).read_bytes()
marks=list(re.finditer(rb'\x00\x00(?:\x00)?\x01',raw))
dynamic=None
for i,m in enumerate(marks):
    nal=raw[m.end():marks[i+1].start() if i+1<len(marks) else len(raw)].rstrip(b'\0')
    if (nal[0]>>1)&63==39 and b'\xb5\x00\x3c\x00\x01\x04' in nal:
        dynamic=nal
        break
assert dynamic
# In this synthetic fixture only, replace the large encoder-description
# SEI with the HDR10+ message plus filler. Leave all block lengths intact.
done=False
for packet in packets:
    pos=int(packet["pos"]); size=int(packet["size"]); marker=data[pos]; n=1; mask=128
    while not marker&mask:
        mask>>=1; n+=1
        assert n<=8
    offset=pos+n+3
    assert not data[offset-1]&6
    payload=data[offset:offset+size]
    assert "SHA256:"+hashlib.sha256(payload).hexdigest()==packet["data_hash"]
    i=0
    while i<len(payload):
        length=struct.unpack_from(">I",payload,i)[0]
        nal=payload[i+4:i+4+length]
        assert len(nal)==length and length>=2
        if (nal[0]>>1)&63==39 and length>len(dynamic)+20 and b'x265' in nal:
            filler_len=length-len(dynamic)-4
            filler=bytes([0x4c, nal[1]])+b'\xff'*(filler_len-3)+b'\x80'
            replacement=struct.pack(">I",len(dynamic))+dynamic+struct.pack(">I",len(filler))+filler
            assert len(replacement)==4+length
            data[offset+i:offset+i+len(replacement)]=replacement
            done=True
            break
        i+=length+4
    if done: break
assert done, "No large encoder-description SEI available"
Path(target).write_bytes(data)
print("PASS: synthetic HDR10+ fixture retains genuine B-frame order and VFR timestamps")
