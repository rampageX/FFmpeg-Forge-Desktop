MIRNET-V2 IN FFMPEG FORGE  -  NON-COMMERCIAL USE ONLY

This folder is part of FFmpeg Forge. The rest of FFmpeg Forge is under the GNU GPL v3; the files MIRNetv2-*.onnx are not.
They are under the Academic Public License of their authors (LICENSE-MIRNetv2.md): personal, teaching and research use is
free, commercial use needs the permission of the authors. You can delete this folder: only MIRNet-v2 stops working.

Authors      Syed Waqas Zamir, Aditya Arora, Salman Khan, Munawar Hayat, Fahad Shahbaz Khan, Ming-Hsuan Yang, Ling Shao
             "Learning Enriched Features for Fast Image Restoration and Enhancement", IEEE TPAMI, 2022
Source       https://github.com/swz30/MIRNetv2 (commit 9014049), weights of its release v1.0.0

MODIFIED FILES: the weights of the authors were converted to the ONNX format by Source/mirnethelper/export_mirnet.py. The
weights are stored in 16 bits. On real pictures the result differs from the original network by about 0.2 of 255 at most.

MIRNetv2-SR_x2.onnx    SHA-256 d29686af695a0bef8fe3eb9fc450592d1ae96086a06efe5e85aa76221cff6f0b
MIRNetv2-SR_x3.onnx    SHA-256 ac6ffd87a0003204796c74db0433a9c7bd0082e785718aa5604e27bb7f13ecf5
MIRNetv2-SR_x4.onnx    SHA-256 93d77941702fec0699e5f6ffcd38968a54067948c1539950cb101aa4070ee876
MIRNetv2-Denoise.onnx  SHA-256 3005b8ce2a830fcb92a75374aaf2944d9ef48eface3b74149efc658035fc9f0d

The models are run by the helper and the libraries of the folder "winky" (see README-winky.txt). Nothing is sent anywhere.
