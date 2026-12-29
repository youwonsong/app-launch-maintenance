import numpy as np
import pytest

from model import normalize
from synth import PROCESSES, generate

CASES = [(process, label) for process in PROCESSES.values() for label in process.defects]


@pytest.mark.parametrize("process, label", CASES)
def test_every_defect_is_marked(process, label):
    rng = np.random.default_rng(0)
    assert all(generate(rng, label, process=process).mask.any() for _ in range(50))


def test_good_sheet_has_empty_mask():
    assert not generate(np.random.default_rng(0), "good").mask.any()


def test_same_seed_gives_same_sheet():
    a, b = (generate(np.random.default_rng(5), "scratch") for _ in range(2))
    assert np.array_equal(a.image, b.image) and np.array_equal(a.mask, b.mask)


def test_normalize_cancels_light_level():
    image = np.array([[40, 50, 60]], np.uint8)
    np.testing.assert_allclose(normalize(image), normalize(image * 2), atol=1e-6)
