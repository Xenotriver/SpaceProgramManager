"""Export daily heliocentric Earth and Mars-system ICRF positions in km."""
import hashlib
import sys
from pathlib import Path

import numpy as np
from jplephem.spk import SPK

from .ephemeris import END, SOURCE_MD5, START


def bake(kernel: Path, output: Path) -> None:
    with kernel.open("rb") as source:
        if hashlib.file_digest(source, "md5").hexdigest() != SOURCE_MD5:
            raise ValueError("Unexpected DE440 kernel")
    days = np.arange(START.toordinal(), END.toordinal()) + 1721424.5
    with SPK.open(str(kernel)) as spk:
        sun = spk[0, 10].compute(days)
        earth = spk[0, 3].compute(days) + spk[3, 399].compute(days) - sun
        mars = spk[0, 4].compute(days) - sun
        np.vstack((earth, mars)).T.astype("<f4").tofile(output)


if __name__ == "__main__":
    bake(Path(sys.argv[1]), Path(sys.argv[2]))
