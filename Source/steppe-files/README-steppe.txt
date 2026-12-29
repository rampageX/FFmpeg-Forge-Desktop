STEPPE 2.1 IN FFMPEG FORGE

This folder is part of FFmpeg Forge. You can delete it: only Steppe 2.1 stops working.

Author       TensorForger, https://github.com/TensorForger/ComfyUI-Steppe (commit cc222d1), MIT: LICENSE-Steppe.txt, NOTICE-Steppe.txt
             AyVAE is adapted from KVAE-2D-3.0 of Kandinsky Lab, MIT: LICENSE-KVAE.txt
Weights      steppe.safetensors holds the tensors in use of two official files, byte for byte:
             huggingface.co/TensorForger/AyVAE-2D         ayvae_2d.safetensors (RGB encoder, Medium decoder)
               SHA-256 a11885cc512098dccb8320ca52ae1e77c26775cf0dfed03bc5d0c9a6de08c927
             huggingface.co/TensorForger/Steppe-AyVAE-2D  steppe_ayvae_recursive_100M_1step.safetensors
               SHA-256 4e29c6b974b3ad121a3ff4a9dfaeeeff27cfae0cbd25218654f080b620374e03
Graphs       steppe_x2.onnx and steppe_x4.onnx were written by Source/steppehelper/export_steppe.py. Away from the borders of
             the picture, the result is the one of the official Python code. At the borders, FFmpeg Forge repeats the edge pixels outwards.

steppe.safetensors   SHA-256 eb9428abeb239cc4bb9907f0a5cd2cebdf071f4ad5b8cbcb75a3ae4aaf96efae
steppe_x2.onnx       SHA-256 1ff3877d8ed508784b4eed288545953ae53db25f0dd49b38a6ea2b42d5395375
steppe_x4.onnx       SHA-256 26ca953c5abd6ef5307465faa7601cbde947a39651085cd1f53f70d95702699f

The model is run by the helper and the libraries of the folder "winky" (see README-winky.txt). Nothing is sent anywhere.
