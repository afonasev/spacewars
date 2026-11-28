"""Bake the normal and far tiers of the flat-shaded White Meridian gypsum outcrops.

Run after exporting WhiteMeridian with MapModelLodReview.Export. The reduced
JSON uses the same schema as MapModelLodAssets.Bake. Requires numpy and
meshoptimizer 0.2.30a0. Boundary vertices stay on the authored footprint.
"""
import argparse
import json
from pathlib import Path

import meshoptimizer
import numpy as np


def reduce_rock(source, tier, fraction):
    if source['uv'] or source['colors'] or source['tangents'] or len(source['submeshes']) != 1:
        raise ValueError('Expected a flat gypsum mesh with a single material and world-space shading')
    vertices = np.asarray(source['vertices'], dtype=np.float32)
    # Weld face-local shading vertices only for edge adjacency. meshoptimizer
    # returns indices into the original positions and locks the open lower rim.
    _, keep, remap = np.unique(vertices.round(6), axis=0, return_index=True, return_inverse=True)
    points = np.ascontiguousarray(vertices[keep])
    indices = np.ascontiguousarray(remap[source['submeshes'][0]], dtype=np.uint32)
    result = np.empty_like(indices)
    count = meshoptimizer.simplify(result, indices, points,
        target_index_count=3*int(len(indices)*fraction/3), target_error=.025,
        options=meshoptimizer.SIMPLIFY_LOCK_BORDER)
    faces = points[result[:count]].reshape(-1, 3, 3)
    normals = np.cross(faces[:,1]-faces[:,0], faces[:,2]-faces[:,0])
    area = np.linalg.norm(normals, axis=1)
    valid = area > 0
    faces = faces[valid]
    normals = normals[valid] / area[valid, None]
    if not 0 < len(faces) <= len(indices)//3:
        raise ValueError('Unexpected gypsum reduction')
    return dict(hash=source['hash'], tier=tier, vertices=faces.reshape(-1,3).tolist(),
                normals=np.repeat(normals,3,axis=0).tolist(), uv=[], colors=[],
                submeshes=[list(range(3*len(faces)))], recalculateTangents=False)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', required=True, type=Path)
    root = parser.parse_args().root
    dst = root/'reduced'
    dst.mkdir(exist_ok=True)
    for item in json.loads((root/'inventory.json').read_text()):
        if item['group'] != 'WhiteMeridian' or not item['node'].startswith('Gypsum ridge') or item['triangles'] < 100:
            continue
        source = json.loads((root/'source'/(item['hash']+'.json')).read_text())
        for name, fraction in [('normal', .5), ('far', .2)]:
            data = reduce_rock(source, name, fraction)
            (dst/(item['hash']+'-'+name+'.json')).write_text(json.dumps(data, separators=(',',':')))


if __name__ == '__main__':
    main()
