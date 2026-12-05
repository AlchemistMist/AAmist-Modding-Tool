"""Compatibility entry point for the retired saved-sorter exporter."""
# Author: AAmistAI
import argparse

from equipment_apply_state import RETIRED


def export(root, compact, app):
    raise ValueError(RETIRED)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ('root', 'compact', 'app', 'output'):
        parser.add_argument('--' + option, required=True)
    parser.parse_args()
    parser.exit(1, RETIRED + '\n')
