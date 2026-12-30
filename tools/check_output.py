import struct
import sys

# Read first header
with open('Rnnoise/rnnoise_standard.bin', 'rb') as f:
    header = f.read(64)
    magic = header[0:4]
    version, type_id, size, block_size = struct.unpack('<IIII', header[4:20])
    name = header[20:64].decode('utf-8').rstrip('\0')
    
    print(f"Magic: {magic}")
    print(f"Version: {version}, Type: {type_id}, Size: {size}, BlockSize: {block_size}")
    print(f"Name: {name}")
    
    # Read data
    data = f.read(size)
    print(f"Data read: {len(data)} bytes")
    
    # Check padding
    padding = block_size - size
    if padding > 0:
        pad = f.read(padding)
        print(f"Padding read: {len(pad)} bytes")
    
    # Check next position
    pos = f.tell()
    print(f"Position after first array: {pos}")
    
    # Read next header
    next_header = f.read(64)
    next_magic = next_header[0:4]
    print(f"Next magic: {next_magic}")
