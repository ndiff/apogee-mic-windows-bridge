#!/usr/bin/env python3
"""
RNNoise weight packing tool.

Parses upstream rnnoise_data.c / rnnoise_data_little.c and generates compact
binary blobs for embedding in C# exe.

Output format: DNNw blob (see src/write_weights.c)
- Each array: 64-byte header ("DNNw", version=0, type, size, block_size, name[44])
- Followed by data, padded to 64-byte boundary

Usage:
    python tools/rnnoise_pack.py [--standard] [--little] [--all]

Output:
    Rnnoise/rnnoise_standard.bin
    Rnnoise/rnnoise_little.bin
"""

import argparse
import os
import re
import struct
import sys
from pathlib import Path

# Weight types (from src/nnet.h)
WEIGHT_TYPE_FLOAT = 0
WEIGHT_TYPE_INT = 1
WEIGHT_TYPE_QWEIGHT = 2
WEIGHT_TYPE_INT8 = 3

WEIGHT_BLOB_VERSION = 0
WEIGHT_BLOCK_SIZE = 64


def parse_weight_arrays(c_file_path):
    """Parse C source file and extract weight arrays."""
    arrays = []
    
    # Pattern for static const arrays
    # static const float conv1_weights_float[24960] = {
    pattern = re.compile(
        r'static const (float|int|opus_int8)\s+(\w+)\[(\d+)\]\s*=\s*\{([^}]+)\}',
        re.MULTILINE | re.DOTALL
    )
    
    with open(c_file_path, 'r', encoding='utf-8') as f:
        content = f.read()
    
    for match in pattern.finditer(content):
        dtype_str = match.group(1)
        name = match.group(2)
        size = int(match.group(3))
        data_str = match.group(4)
        
        # Parse data values
        # Handle both float and int formats
        if dtype_str == 'float':
            # Extract float values
            values = []
            # Split by comma, handle newlines and whitespace
            parts = re.split(r'[,\s]+', data_str.strip())
            for part in parts:
                part = part.strip()
                if part:
                    try:
                        values.append(float(part))
                    except ValueError:
                        pass
            
            if len(values) != size:
                print(f"Warning: {name} expected {size} values, got {len(values)}")
            
            # Pack as float32 (little-endian)
            data = struct.pack(f'<{len(values)}f', *values)
            type_id = WEIGHT_TYPE_FLOAT
            
        elif dtype_str == 'int':
            # Extract int values
            values = []
            parts = re.split(r'[,\s]+', data_str.strip())
            for part in parts:
                part = part.strip()
                if part:
                    try:
                        values.append(int(part))
                    except ValueError:
                        pass
            
            if len(values) != size:
                print(f"Warning: {name} expected {size} values, got {len(values)}")
            
            # Pack as int32 (little-endian)
            data = struct.pack(f'<{len(values)}i', *values)
            type_id = WEIGHT_TYPE_INT
            
        elif dtype_str == 'opus_int8':
            # Extract int8 values
            values = []
            parts = re.split(r'[,\s]+', data_str.strip())
            for part in parts:
                part = part.strip()
                if part:
                    try:
                        values.append(int(part))
                    except ValueError:
                        pass
            
            if len(values) != size:
                print(f"Warning: {name} expected {size} values, got {len(values)}")
            
            # Pack as int8 (signed char)
            data = struct.pack(f'<{len(values)}b', *values)
            type_id = WEIGHT_TYPE_INT8
        
        else:
            print(f"Warning: unknown type {dtype_str} for {name}")
            continue
        
        arrays.append({
            'name': name,
            'type': type_id,
            'size': size,
            'data': data
        })
    
    return arrays


def write_blob(arrays, output_path):
    """Write DNNw blob file."""
    with open(output_path, 'wb') as f:
        for arr in arrays:
            name = arr['name']
            type_id = arr['type']
            size = arr['size']
            data = arr['data']
            
            # Calculate block_size (padded to 64-byte boundary)
            # Calculate byte size based on type
            if type_id == WEIGHT_TYPE_FLOAT:
                byte_size = size * 4
            elif type_id == WEIGHT_TYPE_INT:
                byte_size = size * 4
            elif type_id == WEIGHT_TYPE_INT8:
                byte_size = size
            else:
                byte_size = size
            # Calculate block_size (padded to 64-byte boundary)
            block_size = ((byte_size + WEIGHT_BLOCK_SIZE - 1) // WEIGHT_BLOCK_SIZE) * WEIGHT_BLOCK_SIZE
            
            # Write header (64 bytes)
            # "DNNw" + version(4) + type(4) + size(4) + block_size(4) + name[44]
            header = struct.pack('<4sIIII', b'DNNw', WEIGHT_BLOB_VERSION, type_id, size, block_size)
            header += name.encode('utf-8').ljust(44, b'\0')[:44]
            
            assert len(header) == WEIGHT_BLOCK_SIZE, f"Header size mismatch: {len(header)}"
            
            f.write(header)
            f.write(data)
            
            # Pad to block_size
            # Calculate byte size based on type
            if type_id == WEIGHT_TYPE_FLOAT:
                byte_size = size * 4
            elif type_id == WEIGHT_TYPE_INT:
                byte_size = size * 4
            elif type_id == WEIGHT_TYPE_INT8:
                byte_size = size
            else:
                byte_size = size
            
            # Pad to block_size
            padding = block_size - byte_size
            if padding > 0:
                f.write(b'\0' * padding)


def main():
    parser = argparse.ArgumentParser(description='Pack RNNoise weights into binary blob')
    parser.add_argument('--standard', action='store_true', help='Pack standard model')
    parser.add_argument('--little', action='store_true', help='Pack little model')
    parser.add_argument('--all', action='store_true', help='Pack all models')
    parser.add_argument('--input-dir', default='../rnnoise-research/rnnoise/src', help='Input directory')
    parser.add_argument('--output-dir', default='Rnnoise', help='Output directory')
    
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
            print(f"Error: {c_path} not found")
            continue
        
        print(f"Parsing {c_path}...")
        arrays = parse_weight_arrays(str(c_path))
        print(f"  Found {len(arrays)} arrays")
        
        print(f"Writing {bin_path}...")
        write_blob(arrays, str(bin_path))
        
        file_size = bin_path.stat().st_size
        print(f"  Output: {file_size:,} bytes ({file_size/1024/1024:.2f} MB)")
    
    print("Done")


if __name__ == '__main__':
    main()
