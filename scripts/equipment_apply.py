"""Equipment Manager local Apply command bridge. Author: AAmistAI."""
import argparse
import json
from pathlib import Path
import sys

from equipment_apply_plan import save_plan
from equipment_apply_transaction import read_plan, validate, execute_plan, recover_run


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--prepare', help='Saved request JSON. Does not mutate game assets or DBs.')
    mode.add_argument('--validate', help='Revalidate an exact reviewed plan')
    mode.add_argument('--apply', help='Apply the exact reviewed plan')
    mode.add_argument('--recover', help='Interrupted operation backup directory')
    parser.add_argument('--plan', help='Output plan path for --prepare')
    parser.add_argument('--expected-plan-id', help='Identity frozen by the review window')
    parser.add_argument('--expected-seal', help='Content seal frozen by the review window')
    args = parser.parse_args()
    try:
        if args.prepare:
            if not args.plan:
                parser.error('--plan is required with --prepare')
            plan = save_plan(json.loads(Path(args.prepare).read_text(encoding='utf-8-sig')), args.plan)
            result = dict(planId=plan['planId'], changes=len(plan['changes']), blockers=plan['blockers'])
        elif args.validate or args.apply:
            plan = read_plan(args.validate or args.apply)
            if args.expected_plan_id and plan['planId'] != args.expected_plan_id:
                raise ValueError('Plan identity no longer matches the review window')
            if args.expected_seal and plan['seal'] != args.expected_seal:
                raise ValueError('Plan contents no longer match the review window')
            result = dict(blockers=validate(plan)) if args.validate else execute_plan(plan)
        else:
            result = recover_run(args.recover)
        print(json.dumps(result))
        return 0
    except Exception as error:
        print('EQUIPMENT APPLY FAILED: ' + str(error), file=sys.stderr)
        return 1


if __name__ == '__main__':
    sys.exit(main())
