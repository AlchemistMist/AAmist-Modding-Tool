"""Optional UI phase updates without mixing them into JSON output. Author: AAmistAI."""
import os
import sys


def report(message):
    if os.environ.get('MIST_APPLY_PROGRESS') == '1':
        print('MIST_APPLY_PROGRESS\t' + message, file=sys.stderr, flush=True)
