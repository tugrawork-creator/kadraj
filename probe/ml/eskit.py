"""eskit.py <in.onnx> <out.onnx>: writes a model down in the words of ONNX opset 11, which the Windows ML of 2020 (Windows 10,
version 2004) understands. The weights stay as they are."""
import sys
import numpy as np
import onnx
from onnx import helper, numpy_helper, TensorProto

def older(source, target):
    m = onnx.load(source); g = m.graph
    fixed = {i.name: numpy_helper.to_array(i) for i in g.initializer}
    for n in g.node:
        if n.op_type == 'Constant':
            a = n.attribute[0]
            if a.name == 'value': fixed[n.output[0]] = numpy_helper.to_array(a.t)
    out, extra, count = [], [], 0
    def const(name, array):
        extra.append(numpy_helper.from_array(np.asarray(array), name)); fixed[name] = array; return name
    for n in g.node:
        attrs = {a.name: helper.get_attribute_value(a) for a in n.attribute}
        op = n.op_type
        if op in ('Squeeze', 'Unsqueeze', 'ReduceSum') and len(n.input) > 1:
            axes = [int(v) for v in np.atleast_1d(fixed[n.input[1]])]
            keep = {k: v for k, v in attrs.items() if k in ('keepdims',)}
            out.append(helper.make_node(op, [n.input[0]], list(n.output), n.name, axes=axes, **keep))
        elif op == 'Split':
            if len(n.input) > 1 and n.input[1]: attrs['split'] = [int(v) for v in fixed[n.input[1]]]
            out.append(helper.make_node(op, [n.input[0]], list(n.output), n.name, **{k: v for k, v in attrs.items() if k in ('axis', 'split')}))
        elif op == 'Reshape':
            assert not attrs.get('allowzero'); out.append(helper.make_node(op, list(n.input), list(n.output), n.name))
        elif op == 'Shape':
            assert not attrs, attrs; out.append(n)
        elif op == 'DequantizeLinear':
            assert np.ndim(fixed[n.input[1]]) == 0 or np.size(fixed[n.input[1]]) == 1; out.append(helper.make_node(op, list(n.input), list(n.output), n.name))
        elif op == 'LayerNormalization':
            # The way it was written before it had a name; the Windows of that time puts it together again by itself.
            assert attrs.get('axis', -1) == -1 and len(n.output) == 1; count += 1; p = f'ln{count}_'; x, scale, bias = n.input
            two, eps = const(p + 'two', np.array(2, np.float32)), const(p + 'eps', np.array(attrs['epsilon'], np.float32))
            for o, i, r, a in (('ReduceMean', [x], 'mean', dict(axes=[-1], keepdims=1)), ('Sub', [x, p + 'mean'], 'diff', {}), ('Pow', [p + 'diff', two], 'sq', {}), ('ReduceMean', [p + 'sq'], 'var', dict(axes=[-1], keepdims=1)),
                               ('Add', [p + 'var', eps], 'vare', {}), ('Sqrt', [p + 'vare'], 'std', {}), ('Div', [p + 'diff', p + 'std'], 'norm', {}), ('Mul', [p + 'norm', scale], 'scaled', {})):
                out.append(helper.make_node(o, i, [p + r], p + r, **a))
            out.append(helper.make_node('Add', [p + 'scaled', bias], list(n.output), n.name))
        elif op == 'DynamicQuantizeLSTM':
            # X, W, R, B, lengths, h, c, P, then scale and zero point of W and of R. Its weights lie the other way round.
            i = list(n.input); used_as = {}
            for w, sc, z in ((i[1], i[8], i[9]), (i[2], i[10], i[11])):
                # One scale for all of it is what the old words know; the weights themselves stay small.
                assert np.size(fixed[sc]) == 1; one = const(w + '_scale1', np.float32(np.ravel(fixed[sc])[0])); zero = const(w + '_zero1', np.ravel(fixed[z])[0])
                out.append(helper.make_node('DequantizeLinear', [w, one, zero], [w + '_f'], w + '_dq')); out.append(helper.make_node('Transpose', [w + '_f'], [w + '_t'], w + '_tr', perm=[0, 2, 1])); used_as[w] = w + '_t'
            w, r = used_as[i[1]], used_as[i[2]]
            out.append(helper.make_node('LSTM', [i[0], w, r, i[3], i[4], i[5], i[6]], list(n.output), n.name, hidden_size=attrs['hidden_size']))
        else:
            assert n.domain in ('', 'ai.onnx'), n.domain
            out.append(n)
    used = {i for n in out for i in n.input}
    keep = [i for i in list(g.initializer) + extra if i.name in used]
    names = {i.name for i in keep}
    inputs = [i for i in g.input if i.name not in names or i.name not in {x.name for x in g.initializer}]
    out = [n for n in out if n.op_type != 'Constant' or n.output[0] in used]
    graph = helper.make_graph(out, g.name, inputs, list(g.output), keep)
    r = helper.make_model(graph, opset_imports=[helper.make_opsetid('', 11)], producer_name='kadraj'); r.ir_version = 6
    for p in m.metadata_props: q = r.metadata_props.add(); q.key, q.value = p.key, p.value
    onnx.checker.check_model(r); onnx.save(r, target)

if __name__ == '__main__': older(*sys.argv[1:3]); print('written', sys.argv[2])
