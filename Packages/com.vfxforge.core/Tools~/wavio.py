"""wav 읽기 하나(12-12): PCM 8·16·24·32비트, IEEE float 32·64비트, WAVE_FORMAT_EXTENSIBLE, 여러 채널.
표준 wave 모듈은 float(형식 3)와 일부 EXTENSIBLE을 거부한다. 산 효과음에 float wav가 흔하다."""
import struct
import numpy as np

PCM, FLOAT, EXTENSIBLE = 1, 3, 0xFFFE


class WavError(ValueError):
    pass


def read(path):
    """wav → (float 배열 [표본, 채널], 표본율). 값은 −1~1."""
    with open(path, "rb") as f:
        data = f.read()
    y, sr, _ = parse(data, path)
    return y, sr


def parse(data, path="wav"):
    """wav 바이트 → (float 배열 [표본, 채널], 표본율, 비트). 다른 도구(measure.py)도 이것으로 읽는다."""
    if len(data) < 12 or data[:4] not in (b"RIFF", b"RF64") or data[8:12] != b"WAVE":
        raise WavError(f"wav가 아니다: {path}")
    fmt = None
    raw = None
    big = None  # RF64: ds64 덩이의 진짜 data 크기(헤더의 32비트 크기는 0xFFFFFFFF)
    i = 12
    while i + 8 <= len(data):
        cid, size = data[i:i + 4], struct.unpack_from("<I", data, i + 4)[0]
        if cid == b"ds64" and size >= 16 and i + 24 <= len(data):
            big = struct.unpack_from("<Q", data, i + 16)[0]
        if cid == b"data" and size == 0xFFFFFFFF:
            size = big if big is not None else len(data) - i - 8
        body = data[i + 8:i + 8 + size]
        if cid == b"fmt ":
            fmt = body
        elif cid == b"data":
            raw = body
            if fmt is not None:
                break
        i += 8 + size + (size & 1)
    if fmt is None or raw is None:
        raise WavError(f"fmt·data 덩이가 없다: {path}")
    if len(fmt) < 16:
        raise WavError(f"fmt 덩이가 짧다({len(fmt)}바이트): {path}")
    tag, ch, sr = struct.unpack_from("<HHI", fmt, 0)
    bits = struct.unpack_from("<H", fmt, 14)[0]
    if tag == EXTENSIBLE and len(fmt) >= 40:
        tag = struct.unpack_from("<H", fmt, 24)[0]  # SubFormat GUID 앞 2바이트
    if ch < 1:
        raise WavError(f"채널이 없다: {path}")
    if sr < 1:
        raise WavError(f"표본율이 0이다: {path}")
    if bits % 8:
        raise WavError(f"읽지 못하는 표본 크기({bits}비트): {path}")
    width = bits // 8
    frame = width * ch
    if width < 1 or frame == 0:
        raise WavError(f"표본 크기를 모른다({bits}비트): {path}")
    raw = raw[:len(raw) - len(raw) % frame]
    if tag == FLOAT and width in (4, 8):
        y = np.frombuffer(raw, "<f4" if width == 4 else "<f8").astype(float)
    elif tag == PCM and width == 1:
        y = (np.frombuffer(raw, np.uint8).astype(float) - 128) / 128
    elif tag == PCM and width == 2:
        y = np.frombuffer(raw, "<i2").astype(float) / 32768
    elif tag == PCM and width == 3:
        b = np.frombuffer(raw, np.uint8).reshape(-1, 3).astype(np.int32)
        v = b[:, 0] | (b[:, 1] << 8) | (b[:, 2] << 16)
        y = np.where(v >= 1 << 23, v - (1 << 24), v).astype(float) / (1 << 23)
    elif tag == PCM and width == 4:
        y = np.frombuffer(raw, "<i4").astype(float) / 2 ** 31
    else:
        raise WavError(f"읽지 못하는 wav 형식(형식 {tag}, {bits}비트): {path}")
    y = np.nan_to_num(y.reshape(-1, ch), nan=0.0, posinf=1.0, neginf=-1.0)
    return y, sr, bits


# 채널 수별 흔한 배치(WAVE 기본 순서). L·R 외에는 어느 쪽으로 가는지: "c" 가운데(양쪽 −3 dB), "l"/"r" 한쪽(−3 dB), "x" 뺀다(LFE).
LAYOUTS = {
    3: "LRc",          # FL FR FC
    4: "LRlr",         # FL FR BL BR (쿼드)
    5: "LRclr",        # FL FR FC BL BR
    6: "LRcxlr",       # 5.1: FL FR FC LFE BL BR
    7: "LRcxclr",      # 6.1: FL FR FC LFE BC SL SR
    8: "LRcxlrlr",     # 7.1: FL FR FC LFE BL BR SL SR
}


def to_stereo(y):
    """[표본, 채널] → [표본, 2]. 모노는 양쪽 같게. 셋 이상은 채널 수별 배치(LAYOUTS)로 가운데·뒤·옆을 −3 dB로 섞고 LFE는 뺀다.
    여덟 넘는 채널은 셋째부터 번갈아 왼쪽·오른쪽."""
    ch = y.shape[1]
    if ch == 1:
        return np.repeat(y, 2, 1)
    if ch == 2 or len(y) == 0:
        return y[:, :2] if ch >= 2 else np.zeros((0, 2))
    k = 0.7071
    L, R = y[:, 0].copy(), y[:, 1].copy()
    lay = LAYOUTS.get(ch) or "LR" + "".join("l" if j % 2 == 0 else "r" for j in range(2, ch))
    for j in range(2, ch):
        c = lay[j]
        if c in "cl":
            L += k * y[:, j]
        if c in "cr":
            R += k * y[:, j]
    st = np.stack([L, R], 1)
    pk_in, pk = np.abs(y).max(), np.abs(st).max()
    return st * (pk_in / pk) if pk > pk_in > 0 else st
