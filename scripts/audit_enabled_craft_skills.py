# Author: AAmistAI
"""Read-only audit of direct CraftEffect links used by enabled recipes."""
import argparse
from collections import Counter
from contextlib import closing
import json
from pathlib import Path
import sqlite3


def audit(db):
    db.row_factory = sqlite3.Row
    refs = list(db.execute("""
        SELECT c.skill_id, s.id AS resolved_id, s.name, COUNT(*) AS recipe_count
        FROM crafts c LEFT JOIN skills s ON s.id=c.skill_id
        WHERE c.enable='t' GROUP BY c.skill_id,s.id,s.name ORDER BY c.skill_id
        """))
    details = []
    recipe_counts = Counter()
    skill_counts = Counter()
    for ref in refs:
        row = dict(ref)
        links = [dict(r) for r in db.execute("""
            SELECT se.id AS link_id,se.enable,se.effect_id,e.actual_type,e.actual_id,
                   ce.id AS craft_effect_id,ce.wi_id
            FROM skill_effects se LEFT JOIN effects e ON e.id=se.effect_id
            LEFT JOIN craft_effects ce ON e.actual_type='CraftEffect' AND ce.id=e.actual_id
            WHERE se.skill_id=? ORDER BY se.id
            """, (row['skill_id'],))]
        craft_links = [r for r in links if r['craft_effect_id'] is not None]
        active = [r for r in craft_links if r['enable']=='t']
        if row['skill_id'] is None or row['skill_id']==0:
            status = 'no_skill_assigned'
        elif row['resolved_id'] is None:
            status = 'missing_skill_row'
        elif active:
            status = 'has_enabled_craft_effect'
        elif craft_links:
            status = 'craft_effect_links_disabled'
        else:
            status = 'no_craft_effect'
        recipe_counts[status] += row['recipe_count']
        if row['skill_id'] is not None and row['skill_id']>0:
            skill_counts[status] += 1
        row.update(status=status,effects=links)
        if status!='has_enabled_craft_effect':
            row['recipes'] = [dict(r) for r in db.execute(
                "SELECT id,title FROM crafts WHERE enable='t' AND skill_id IS ? ORDER BY id",
                (row['skill_id'],))]
        details.append(row)
    total = db.execute("SELECT COUNT(*) FROM crafts WHERE enable='t'").fetchone()[0]
    assert sum(recipe_counts.values())==total
    global_ids = {r[0] for r in db.execute("""
        SELECT DISTINCT se.skill_id FROM skill_effects se
        JOIN skills s ON s.id=se.skill_id JOIN effects e ON e.id=se.effect_id
        JOIN craft_effects ce ON ce.id=e.actual_id WHERE e.actual_type='CraftEffect'
        """)}
    any_recipe_ids = {r[0] for r in db.execute('SELECT DISTINCT skill_id FROM crafts WHERE skill_id>0')}
    enabled_craft_ids = {r['skill_id'] for r in details if r['status']=='has_enabled_craft_effect'}
    assert enabled_craft_ids<=global_ids
    summary = {
        'enabled_recipes':total,
        'distinct_positive_skill_ids_referenced':sum(skill_counts.values()),
        'existing_referenced_skills':sum(v for k,v in skill_counts.items() if k!='missing_skill_row'),
        'skill_status_counts':dict(skill_counts),
        'recipe_status_counts':dict(recipe_counts),
        'unassigned_recipe_counts': {
            'null':sum(r['recipe_count'] for r in details if r['skill_id'] is None),
            'zero':sum(r['recipe_count'] for r in details if r['skill_id']==0)},
        'global_skills_with_direct_craft_effect':len(global_ids),
        'global_craft_effect_skills_referenced_by_any_recipe':len(global_ids & any_recipe_ids),
        'global_craft_effect_skills_not_referenced_by_any_recipe':len(global_ids-any_recipe_ids),
        'global_craft_effect_skills_referenced_only_by_disabled_recipes':len((global_ids & any_recipe_ids)-enabled_craft_ids)}
    return {'source_open_mode':'read-only','criterion':"crafts.enable='t'; direct skill_effects -> effects(actual_type=CraftEffect) -> craft_effects; enabled link checked separately",'summary':summary,'referenced_skills':details}


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--database',type=Path,default=Path('MistBin/Mist_game_data/db/mist_compact.sqlite3'))
    parser.add_argument('--output',type=Path,default=Path('scripts/sql/enabled_craft_skill_audit.json'))
    args=parser.parse_args()
    with closing(sqlite3.connect(args.database.resolve().as_uri()+'?mode=ro',uri=True)) as db:
        result=audit(db)
    result['database']=str(args.database.resolve())
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(result,indent=2,ensure_ascii=True)+'\n',encoding='utf-8')
    print(json.dumps(result['summary'],indent=2))
    print(args.output.resolve())


if __name__=='__main__':
    main()
