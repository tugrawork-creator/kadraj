"""What is inside of the models, and a version of them that the Windows of 2020 can read (ONNX opset 11)."""
import collections, os, sys
import onnx
from onnx import numpy_helper, helper, TensorProto
sys.path.insert(0, 'probe')
from measure2 import get
REPO = 'ufakai/ufakzeka-kulak/resolve/886194bb06f71460169cd741e1fd8ed515fd9d1c/sherpa-onnx-tdt'
for n in ('encoder.int8.onnx', 'decoder.int8.onnx', 'joiner.int8.onnx', 'tokens.txt'):
    f = str(get(f'{REPO}/{n}', f'model/{n}'))
    print('==', n, os.path.getsize(f))
    if not n.endswith('onnx'): print(open(f, encoding='utf-8').read()[:300].replace('\n', ' | ')); print(sum(1 for _ in open(f, encoding='utf-8')), 'tokens'); continue
    m = onnx.load(f); g = m.graph
    print('ir', m.ir_version, 'opsets', [(o.domain, o.version) for o in m.opset_import], 'by', m.producer_name, m.producer_version)
    say = lambda v: v.name + ':' + str(v.type.tensor_type.elem_type) + str([d.dim_param or d.dim_value for d in v.type.tensor_type.shape.dim])
    ini = {i.name for i in g.initializer}
    print('in', [say(v) for v in g.input if v.name not in ini]); print('out', [say(v) for v in g.output])
    print('meta', {p.key: p.value[:120] for p in m.metadata_props})
    c = collections.Counter((x.domain or '') + ':' + x.op_type for x in g.node); print('ops', dict(c.most_common()))
    print('sub graphs', [(x.op_type, a.name, len(a.g.node)) for x in g.node for a in x.attribute if a.type == onnx.AttributeProto.GRAPH][:10])
    seen = set()
    for x in g.node:
        if x.op_type in seen: continue
        seen.add(x.op_type); print('   ', x.op_type, len(x.input), 'in', len(x.output), 'out', {a.name: helper.get_attribute_value(a) for a in x.attribute if a.type != onnx.AttributeProto.GRAPH and a.type != onnx.AttributeProto.TENSOR})
