#!/usr/bin/env python3
"""
RNNoise weight packing tool.

Parses upstream rnnoise_data.c / rnnoise_data_little.c and generates binary
blobs for embedding in the C# exe.

Output format: DNNw blob (see upstream src/write_weights.c / nnet.h):
- Each array: 64-byte header ("DNNw", version=0, type, size, block_size, name[44])
  where size and block_size are BYTE counts; block_size = size rounded up to 64.
- Followed by `size` data bytes, then zero padding up to block_size.

The C# implementation uses RNNoise's float weight path (compute_linear_ picks
float_weights whenever present, which is what the reference build embeds), so
only the float-path arrays are packed: *_weights_float, *_bias, and the GRU
recurrent *_weights_diag. int8 / idx / scale / subias arrays are not needed.

Usage:
    python tools/rnnoise_pack.py [--standard] [--little] [--all] [--all-arrays]
"""

import argparse
import os
import re
import struct
from pathlib import Path

WEIGHT_TYPE_FLOAT = 0
WEIGHT_TYPE_INT = 1
WEIGHT_TYPE_QWEIGHT = 2
WEIGHT_TYPE_INT8 = 3

WEIGHT_BLOB_VERSION = 0
WEIGHT_BLOCK_SIZE = 64

FLOAT_PATH_ARRAYS = [
    "conv1_weights_float", "conv1_bias",
    "conv2_weights_float", "conv2_bias",
    "gru1_input_weights_float", "gru1_input_weights_idx", "gru1_input_bias",
    "gru1_recurrent_weights_float", "gru1_recurrent_weights_idx", "gru1_recurrent_bias", "gru1_recurrent_weights_diag",
    "gru2_input_weights_float", "gru2_input_weights_idx", "gru2_input_bias",
    "gru2_recurrent_weights_float", "gru2_recurrent_weights_idx", "gru2_recurrent_bias", "gru2_recurrent_weights_diag",
    "gru3_input_weights_float", "gru3_input_weights_idx", "gru3_input_bias",
    "gru3_recurrent_weights_float", "gru3_recurrent_weights_idx", "gru3_recurrent_bias", "gru3_recurrent_weights_diag",
    "dense_out_weights_float", "dense_out_bias",
    "vad_dense_weights_float", "vad_dense_bias",
]


def parse_weight_arrays(c_file_path):
    arrays = []
    pattern = re.compile(
        r'static const (float|int|opus_int8)\s+(\w+)\[(\d+)\]\s*=\s*\{([^}]+)\}',
        re.MULTILINE | re.DOTALL
    )
    content = Path(c_file_path).read_text(encoding='utf-8')
    for match in pattern.finditer(content):
        dtype_str = match.group(1)
        name = match.group(2)
        size = int(match.group(3))
        data_str = match.group(4)
        parts = [p for p in re.split(r'[,\s]+', data_str.strip()) if p]
        if dtype_str == 'float':
            values = [float(p) for p in parts]
            data = struct.pack('<%df' % len(values), *values)
            type_id = WEIGHT_TYPE_FLOAT
        elif dtype_str == 'int':
            values = [int(p) for p in parts]
            data = struct.pack('<%di' % len(values), *values)
            type_id = WEIGHT_TYPE_INT
        elif dtype_str == 'opus_int8':
            values = [int(p) for p in parts]
            data = struct.pack('<%db' % len(values), *values)
            type_id = WEIGHT_TYPE_INT8
        else:
            continue
        if len(values) != size:
            raise ValueError("%s: expected %d values, got %d" % (name, size, len(values)))
        arrays.append({'name': name, 'type': type_id, 'size': size, 'data': data})
    return arrays


def write_blob(arrays, output_path, trim):
    by_name = dict((a['name'], a) for a in arrays)
    if trim:
        missing = [n for n in FLOAT_PATH_ARRAYS if n not in by_name]
        if missing:
            raise ValueError("missing arrays: %s" % missing)
        selected = [by_name[n] for n in FLOAT_PATH_ARRAYS]
    else:
        selected = arrays
    total = 0
    with open(output_path, 'wb') as f:
        for arr in selected:
            name = arr['name']
            type_id = arr['type']
            data = arr['data']
            byte_size = len(data)
            block_size = ((byte_size + WEIGHT_BLOCK_SIZE - 1) // WEIGHT_BLOCK_SIZE) * WEIGHT_BLOCK_SIZE
            header = struct.pack('<4sIIII', b'DNNw', WEIGHT_BLOB_VERSION, type_id, byte_size, block_size)
            header += name.encode('ascii').ljust(44, b'\0')[:44]
            assert len(header) == WEIGHT_BLOCK_SIZE
            f.write(header)
            f.write(data)
            pad = block_size - byte_size
            if pad > 0:
                f.write(b'\0' * pad)
            total += WEIGHT_BLOCK_SIZE + block_size
    return len(selected), total


def main():
    parser = argparse.ArgumentParser(description='Pack RNNoise weights into binary blob')
    parser.add_argument('--standard', action='store_true')
    parser.add_argument('--little', action='store_true')
    parser.add_argument('--all', action='store_true')
    parser.add_argument('--all-arrays', action='store_true', help='pack every array instead of the float path subset')
    parser.add_argument('--input-dir', default='../rnnoise-research/rnnoise/src')
    parser.add_argument('--output-dir', default='Rnnoise')
    args = parser.parse_args()

    if not (args.standard or args.little or args.all):
        args.all = True

    input_dir = Path(args.input_dir)
    output_dir = Path(args.output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)

    models = []
    if args.standard or args.all:
        models.append(('rnnoise_data.c', 'rnnoise_standard.bin'))
    if args.little or args.all:
        models.append(('rnnoise_data_little.c', 'rnnoise_little.bin'))

    for c_file, bin_file in models:
        c_path = input_dir / c_file
        bin_path = output_dir / bin_file
        if not c_path.exists():
            print("Error: %s not found" % c_path)
            continue
        arrays = parse_weight_arrays(str(c_path))
        n, total = write_blob(arrays, str(bin_path), trim=not args.all_arrays)
        print("%s -> %s: %d/%d arrays, %d bytes (%.2f MB)" % (
            c_file, bin_file, n, len(arrays), bin_path.stat().st_size, bin_path.stat().st_size / 1048576.0))


if __name__ == '__main__':
    main()

