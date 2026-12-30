"""Prepara i file AI di LUMEN: python build/prepara-modello.py <cartella di destinazione>
Serve onnx e numpy. Scarica SigLIP 2 (Apache 2.0) da una revisione fissata e controlla l'impronta di ogni file."""
import hashlib, pathlib, struct, sys, tempfile, urllib.request
import numpy as np, onnx
from onnx import TensorProto, helper, numpy_helper

BASE = 'https://huggingface.co/onnx-community/siglip2-base-patch16-224-ONNX/resolve/dedd1e35000301332db9d8d769b3c0f9d5af72ad/'
FILES = {
    'onnx/vision_model_q4.onnx': '03e61be280fb24114facd87a1e1e6b2b654aad49845686da2f930c72740914aa',
    'onnx/text_model_q4.onnx': 'debdfb569a650dccafa48592aae3c6b7614b2db29a428569e30ee97f1d5f39ed',
    'tokenizer.model': '61a7b147390c64585d6c3543dd6fc636906c9af3865a5548f27f31aee1d4c8e2',
}

def fetch(name, to):
    digest = hashlib.sha256()
    with urllib.request.urlopen(BASE + name, timeout=120) as source, open(to, 'wb') as file:
        while chunk := source.read(1 << 20):
            digest.update(chunk)
            file.write(chunk)
    if digest.hexdigest() != FILES[name]: raise SystemExit(f'{name}: impronta diversa da quella attesa')

def cut_vocabulary(model, out):
    """Toglie dal modello la tabella delle parole, 768 MB, e la scrive a parte in un quarto dello spazio: int8 con una scala per riga."""
    graph = model.graph
    table = max(graph.initializer, key=lambda i: np.prod(i.dims))
    node, = [n for n in graph.node if table.name in n.input]
    words = numpy_helper.to_array(table).astype(np.float32)
    scale = np.abs(words).max(1, keepdims=True) / 127
    scale[scale == 0] = 1
    with open(out / 'vocabolario.bin', 'wb') as file:
        file.write(struct.pack('<ii', *words.shape))
        file.write(scale.astype('<f4').tobytes())
        file.write(np.clip(np.rint(words / scale), -127, 127).astype(np.int8).tobytes())
    graph.initializer.remove(table)
    graph.node.remove(node)
    for unused in [i for i in graph.input if not any(i.name in n.input for n in graph.node)]: graph.input.remove(unused)
    graph.input.append(helper.make_tensor_value_info(node.output[0], TensorProto.FLOAT, ['batch', 64, words.shape[1]]))
    onnx.save(model, out / 'testo.onnx')

out = pathlib.Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)
fetch('onnx/vision_model_q4.onnx', out / 'vista.onnx')
fetch('tokenizer.model', out / 'parole.model')
with tempfile.TemporaryDirectory() as temp:
    text = pathlib.Path(temp) / 'testo.onnx'
    fetch('onnx/text_model_q4.onnx', text)
    cut_vocabulary(onnx.load(text), out)
for file in sorted(out.iterdir()): print(f'{file.name}: {file.stat().st_size / 1e6:.0f} MB')
