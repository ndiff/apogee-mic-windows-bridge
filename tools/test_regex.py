import re

pattern = re.compile(
    r'static const (float|int|opus_int8)\s+(\w+)\[(\d+)\]\s*=\s*\{([^}]+)\}',
    re.MULTILINE | re.DOTALL
)

with open('../rnnoise-research/rnnoise/src/rnnoise_data.c', 'r', encoding='utf-8') as f:
    content = f.read()

count = 0
for match in pattern.finditer(content):
    dtype = match.group(1)
    name = match.group(2)
    size = int(match.group(3))
    data_str = match.group(4)
    count += 1
    if count <= 3:
        print(f"Array {count}: {name}, type={dtype}, size={size}")
        values = [float(x.strip()) for x in data_str.split(',') if x.strip()]
        print(f"  Actual values: {len(values)}")
        if len(values) != size:
            print(f"  MISMATCH!")
