import onnx,numpy as np
from onnx import numpy_helper as h,helper,TensorProto
m=onnx.load('m/text_model_q4.onnx');g=m.graph
I={i.name:i for i in g.initializer}
big=max(g.initializer,key=lambda i:np.prod(i.dims));print(big.name,big.dims,big.data_type)
node=[n for n in g.node if big.name in n.input][0];print(node.op_type,node.input,node.output)
W=h.to_array(big).astype(np.float32)
s=np.abs(W).max(1,keepdims=True)/127;s[s==0]=1
q=np.clip(np.rint(W/s),-127,127).astype(np.int8)
print('errore medio',np.abs(q*s-W).mean()/np.abs(W).mean())
np.save('emb_q.npy',q);np.save('emb_s.npy',s.astype(np.float32))
g.initializer.remove(big);out=node.output[0];g.node.remove(node)
g.input.append(helper.make_tensor_value_info(out,TensorProto.FLOAT,['batch',64,768]))
onnx.save(m,'m/text_cut.onnx');print([i.name for i in g.input])
