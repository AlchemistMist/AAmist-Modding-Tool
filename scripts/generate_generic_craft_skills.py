# Author: AAmistAI
"""Emit explicit SQLite INSERT statements for the audited shared craft profile.
No skill/template rows are read or copied. Every skill owns its effect and craft payload. --validate uses a disposable DB backup.
"""
import argparse
from contextlib import closing
from pathlib import Path
import sqlite3
import tempfile
import json

COSTS = [1,2,3,5,10,15,20,25,50,100,150,200,250,500,1000]
# Actability ID, name, existing profession icon, existing vocation tag.
PROFESSIONS = [
 (1,'Alchemy',16974,1523),(2,'Construction',16975,1556),
 (3,'Cooking',16976,1524),(4,'Handicrafts',16977,1515),
 (5,'Husbandry',16978,1303),(6,'Farming',16979,1518),
 (7,'Fishing',16980,1564),(8,'Logging',16981,1521),
 (9,'Gathering',16982,2406),(10,'Machining',16983,1517),
 (11,'Metalwork',16984,1516),(12,'Printing',16985,1525),
 (13,'Mining',16986,1528),(14,'Masonry',16987,1522),
 (15,'Tailoring',16988,1527),(16,'Leatherwork',16989,1514),
 (17,'Weaponry',16990,1520),(18,'Carpentry',16991,1519),
 (20,'Larceny',16993,1565),(31,'Commerce',16994,1526),
 (33,'Artistry',16996,1566),(34,'Exploration',16997,1698)]
# Reviewed recipe/action WI choice. Full evidence and inferred exceptions are in the README.
PROFESSION_WI = {
 1:51, 2:41, 3:53, 4:57, 5:79, 6:79, 7:41, 8:79, 9:79,
 10:40, 11:62, 12:60, 13:73, 14:48, 15:56, 16:44, 17:43,
 18:42, 20:41, 31:41, 33:37, 34:60}
# Source equipment-buff tag, existing haste buff. Verified against skill_modifiers vocation tags.
HASTE = {
 1:(1704,11428), 2:(1700,11424), 3:(1705,11429), 4:(1699,11383),
 5:(1705,11429), 6:(1704,11428), 7:(1703,11427), 8:(1700,11424),
 9:(1701,11425), 10:(1702,11426), 11:(1703,11427), 12:(1705,11429),
 13:(1702,11426), 14:(1701,11425), 15:(1699,11383), 16:(1704,11428),
 17:(1700,11424), 18:(1701,11425), 20:(1702,11426), 31:(1703,11427),
 33:(1699,11383), 34:(1700,11424)}
MARKER = 'Mist: Generic Craft Skills'  
MARKER_ID = 6500
# Every field is explicitly set. None is inherited from a native skill.
PROFILE = {
 'id':0,'name':'','desc':'','cost':0,'icon_id':0,'show':'t',
 'start_anim_id':59,'fire_anim_id':48,'ability_id':0,'mana_cost':0,
 'timing_id':1,'weapon_slot_for_autoattack_id':0,'cooldown_time':0,
 'casting_time':5000,'ignore_global_cooldown':'f','effect_delay':0,
 'effect_speed':0.0,'effect_repeat_count':0,'effect_repeat_tick':0,
 'category_id':6,'active_weapon_id':0,'target_type_id':8,
 'target_selection_id':2,'target_relation_id':0,'target_area_count':1,
 'target_area_radius':0,'weapon_slot_for_angle_id':-1,'target_angle':0,
 'weapon_slot_for_range_id':-1,'min_range':0,'max_range':4,
 'keep_stealth':'f','stop_autoattack':'f','aggro':0,'fx_group_id':None,
 'projectile_id':None,'check_obstacle':'t','channeling_time':0,
 'channeling_tick':0,'channeling_mana':0,'channeling_anim_id':None,
 'channeling_target_buff_id':None,'target_area_angle':360,'ability_level':1,
 'channeling_doodad_id':None,'cooldown_tag_id':None,'skill_controller_id':0,
 'repeat_count':1,'repeat_tick':100,'toggle_buff_id':None,'target_dead':'f',
 'channeling_buff_id':None,'reagent_corpse_status_id':0,'level_step':1,
 'valid_height':0.0,'target_valid_height':0.0,'stop_casting_on_big_hit':'f',
 'stop_channeling_on_big_hit':'f','auto_learn':'f','mainhand_tool_id':None,
 'offhand_tool_id':None,'front_angle':0,'mana_level_md':0.0,
 'twohand_fire_anim_id':None,'unmount':'f','damage_type_id':None,
 'milestone_id':5,'match_animation':'f','plot_id':None,'use_anim_time':'f',
 'start_autoattack':'f','consume_lp':0,'target_alive':'t','web_desc':'',
 'target_water':'t','use_skill_camera':'f','controller_camera':'f',
 'camera_speed':0.0,'controller_camera_speed':0,'camera_max_distance':0.0,
 'camera_duration':0.0,'camera_acceleration':0.0,'camera_slow_down_distance':0.0,
 'camera_hold_z':'f','casting_inc':0,'casting_cancelable':'f',
 'casting_delayable':'t','channeling_cancelable':'f','target_offset_angle':0.0,
 'target_offset_distance':0.0,'actability_group_id':0,'plot_only':'f',
 'pitch_angle':0.0,'skill_controller_at_end':'f','end_skill_controller':'f',
 'string_instrument_start_anim_id':None,'percussion_instrument_start_anim_id':None,
 'tube_instrument_start_anim_id':None,'string_instrument_fire_anim_id':None,
 'percussion_instrument_fire_anim_id':None,'tube_instrument_fire_anim_id':None,
 'or_unit_reqs':'f','default_gcd':'t','show_target_casting_time':'t',
 'valid_height_edge_to_edge':'t','link_equip_slot_id':-1,'keep_mana_regen':'t',
 'crime_point':0,'level_rule_no_consideration':'f','use_weapon_cooldown_time':'f',
 'synergy_icon1_buffkind':'t','synergy_icon1_id':0,'synergy_icon2_buffkind':'t',
 'synergy_icon2_id':0,'combat_dice_id':4,'can_active_weapon_without_anim':'f',
 'custom_gcd':0,'cancel_ongoing_buffs':'t','cancel_ongoing_buff_exception_tag_id':None,
 'match_animation_count':'f','dual_wield_fire_anim_id':None,'auto_fire':'f',
 'check_terrain':'f','target_only_water':'f','target_preoccupied':'f',
 'stop_channeling_on_start_skill':'f','stop_casting_by_turn':'f',
 'target_my_npc':'f','gain_life_point':0,'target_fishing':'f',
 'auto_reuse':'f','auto_reuse_delay':0,'skill_points':0,'doodad_hit_family':0,
 'sensitive_operation':'t','name_tr':'t','desc_tr':'f','web_desc_tr':'f',
 'first_reagent_only':'f','target_decal_radius':0,'doodad_bundle_id':0,
 'skip_quest_apply_use_item':'f','calc_user_level':'f','casting_useable':'f',
 'skip_validate_source':'f','char_race_id':0,'max_combat_resource':0,
 'min_combat_resource':0,'account_cooldown':'f','switch_to_skill_cooldown':'f',
 'second_cooldown_tag_id':None,'third_cooldown_tag_id':None,
 'is_dropable_backpack':'f','charge_count':0,'charge_cooldown_time':0,
 'precedence_skill_id':0,'comments':'','req_points':0,'weapon_gcd_id':-1,
 'random_unit_targeting':'f','targetable_stealth':'f','target_unit_param':119,
 'shot_gun_start_anim_id':None,'shot_gun_fire_anim_id':None,
 'combat_resource_id':None,'use_input_direction':'f','use_condition_bits':1,
 'skill_learn_item_id':0,'skill_learn_item_amount':0}
EFFECT = {
 'id':0,'skill_id':0,'effect_id':0,'weight':0,'start_level':1,'end_level':99,
 'friendly':'t','non_friendly':'t','target_buff_tag_id':None,
 'target_nobuff_tag_id':None,'source_buff_tag_id':None,'source_nobuff_tag_id':None,
 'chance':100,'front':'t','back':'t','target_npc_tag_id':None,
 'application_method_id':1,'synergy_text':'f','consume_source_item':'f',
 'consume_item_id':0,'consume_item_count':1,'always_hit':'f','item_set_id':0,
 'interaction_success_hit':'f','enable':'t','start_casting_use_chance':1,
 'end_casting_use_chance':100,'start_combat_resource':0,'end_combat_resource':0,
 'check_target_tag_src':'f','check_no_target_tag_src':'f','check_source_tag_src':'f',
 'check_no_source_tag_src':'f','excute_effect_on_fire':'f',
 'source_buff_stack_count_min':0,'source_buff_stack_count_max':0,
 'target_buff_stack_count_min':0,'target_buff_stack_count_max':0,
 'source_except_buff_stack_count_min':0,'source_except_buff_stack_count_max':0,
 'target_except_buff_stack_count_min':0,'target_except_buff_stack_count_max':0,
 'target_combat_resource_id':None}
LANGUAGES = ['ko','en_us','zh_cn','ja','ru','zh_tw','de','fr','th','ind','en_sg','pt','es']

def literal(v):
    if v is None:return 'NULL'
    if isinstance(v,str):return "'"+v.replace("'","''")+"'"
    return str(v)

def insert(table, row):
    return 'INSERT OR IGNORE INTO '+table+' ('+','.join('"'+k+'"' for k in row)+') VALUES ('+','.join(literal(v) for v in row.values())+');'

def planned_rows(prefix='Crafting: ',suffix=''):
    result={'skills':[], 'effects':[], 'craft_effects':[], 'buff_effects':[], 'skill_effects':[], 'tagged_skills':[], 'localized_texts':[], 'tags':[{'id':MARKER_ID,'name':MARKER,'desc':'Reusable profession recipe skills maintained by Mist.','translate':'f'}]}
    ordinal=0
    for profession,name,icon,tag in PROFESSIONS:
        for i,labor in enumerate(COSTS,1):
            ordinal+=1;id=60000+profession*100+i
            description=f'Reusable {name} recipe skill. Labor: {labor}.'
            row=PROFILE | {'id':id,'name':f'Crafting: {name} [{labor} labor]', 'desc':description,'web_desc':'Reusable recipe skill.','icon_id':icon,'consume_lp':labor,'actability_group_id':profession}
            result['skills'].append(row)
            result['craft_effects'].append({'id':2000+ordinal,'wi_id':PROFESSION_WI[profession]})
            result['effects'].append({'id':120000+ordinal,'actual_id':2000+ordinal,'actual_type':'CraftEffect'})
            result['skill_effects'].append(EFFECT | {'id':90000+ordinal,'skill_id':id,'effect_id':120000+ordinal})
            source_tag,haste_buff = HASTE[profession]
            result['buff_effects'].append({'id':60000+ordinal,'buff_id':haste_buff,'chance':100,'stack':1,'ab_level':0})
            result['effects'].append({'id':121000+ordinal,'actual_id':60000+ordinal,'actual_type':'BuffEffect'})
            result['skill_effects'].append(EFFECT | {'id':91000+ordinal,'skill_id':id,'effect_id':121000+ordinal,
                'source_buff_tag_id':source_tag,'application_method_id':3,'consume_item_id':None,'item_set_id':None})
            for j,tag_id in enumerate([1157,tag,MARKER_ID]):result['tagged_skills'].append({'id':90000+(ordinal-1)*3+j+1,'tag_id':tag_id,'skill_id':id})
            for j,(field,text) in enumerate([('name',f'{prefix}{name}{suffix} [{labor} labor]'),('desc',description),('web_desc','Reusable recipe skill.')]):
                row={'id':900000+(ordinal-1)*3+j+1,'tbl_name':'skills','tbl_column_name':field,'idx':id} | {language:'' for language in LANGUAGES}
                row['en_us']=text;result['localized_texts'].append(row)
    return result

def guard(condition):return 'INSERT OR ROLLBACK INTO _mist_craft_assert SELECT CASE WHEN '+condition+' THEN 1 ELSE 0 END;'

def generate(prefix='Crafting: ',suffix=''):
    plan=planned_rows(prefix,suffix)
    out=['-- Author: AAmistAI', '-- SQLite: execute the WHOLE file, stop on first error; do not nest transactions.', '-- Explicit shared profile, no live source skill/template copying.', '-- 330 skills:22 professions x15 labor values. Five-second base cast for every skill.', '-- Each skill owns a CraftEffect chain and a source-tag-gated Workmans Haste BuffEffect chain.', '-- All skill/junction/tag/localization IDs are fixed and identical across databases.', '-- Existing matching rows are left unchanged. Unrelated reserved-ID occupants abort.', '-- Raw and English display names include [N labor]; comments are blank.', '-- Client game data/localization must be synchronized. No in-game client test is claimed.', 'BEGIN IMMEDIATE;', 'CREATE TEMP TABLE _mist_craft_assert(ok INTEGER CHECK(ok=1));']
    # Shared presentation references and reviewed WI groups must exist; no existing effects are reused.
    out.append(guard("EXISTS(SELECT 1 FROM anims WHERE id=59) AND EXISTS(SELECT 1 FROM anims WHERE id=48) AND EXISTS(SELECT 1 FROM milestones WHERE id=5 AND release='t') AND EXISTS(SELECT 1 FROM tags WHERE id=1157)"))
    for profession,name,icon,tag in PROFESSIONS:
        wi = PROFESSION_WI[profession]
        out.append(guard(f"EXISTS(SELECT 1 FROM actability_groups WHERE id={profession}) AND EXISTS(SELECT 1 FROM icons WHERE id={icon}) AND EXISTS(SELECT 1 FROM tags WHERE id={tag}) AND EXISTS(SELECT 1 FROM enum_world_interactions w JOIN wi_group_wis g ON g.wi_id=w.id WHERE w.id={wi} AND g.wi_group_id IN (1,2))"))
        source_tag,haste_buff = HASTE[profession]
        out.append(guard(f"EXISTS(SELECT 1 FROM tags WHERE id={source_tag}) AND EXISTS(SELECT 1 FROM tagged_buffs tb JOIN buffs b ON b.id=tb.buff_id WHERE tb.tag_id={source_tag}) AND EXISTS(SELECT 1 FROM buffs WHERE id={haste_buff}) AND EXISTS(SELECT 1 FROM skill_modifiers WHERE owner_type='Buff' AND owner_id={haste_buff} AND tag_id={tag} AND skill_attribute_id=4 AND unit_modifier_type_id=1 AND value=-8 AND enable='t')"))
    out.append(guard("NOT EXISTS(SELECT 1 FROM tags WHERE name="+literal(MARKER)+f' AND id<>{MARKER_ID})'))
    # BEFORE INSERT runs even when OR IGNORE later skips an existing primary key.
    # Strict full-row guards therefore reject unrelated occupants and edited rows,
    # and RAISE(ROLLBACK) undoes earlier inserts if a later table conflicts.
    for table,rows in plan.items():
        expected=','.join(literal(k) for k in rows[0])
        out.append(guard(f"(SELECT COUNT(*) FROM pragma_table_info('{table}'))={len(rows[0])} AND NOT EXISTS(SELECT 1 FROM pragma_table_info('{table}') WHERE name NOT IN ({expected}))"))
        differences=' OR '.join('existing."'+k+'" IS NOT NEW."'+k+'"' for k in rows[0] if k!='id')
        out.append('CREATE TEMP TRIGGER _mist_guard_'+table+' BEFORE INSERT ON main.'+table+' WHEN EXISTS(SELECT 1 FROM '+table+' existing WHERE existing.id=NEW.id AND ('+differences+")) BEGIN SELECT RAISE(ROLLBACK,'Conflicting reserved row in "+table+"'); END;")
    ids=','.join(str(r['id']) for r in plan['skills'])
    out.append(guard("NOT EXISTS(SELECT 1 FROM localized_texts WHERE tbl_name='skills' AND idx IN ("+ids+") AND id NOT BETWEEN 900001 AND 900990)"))
    for table,reference in [('skill_effects','skill_id'),('tagged_skills','skill_id')]:
        owned_ids=','.join(str(row['id']) for row in plan[table])
        out.append(guard(f'NOT EXISTS(SELECT 1 FROM {table} WHERE {reference} IN ({ids}) AND id NOT IN ({owned_ids}))'))
    for table in ['skill_products','skill_reagents','skill_req_skills']:
        out.append(guard(f'NOT EXISTS(SELECT 1 FROM {table} WHERE skill_id IN ({ids}))'))
    effect_ids=','.join(str(r['id']) for r in plan['effects'])
    payload_ids=','.join(str(r['id']) for r in plan['craft_effects'])
    out.append(guard(f"NOT EXISTS(SELECT 1 FROM skill_effects WHERE effect_id IN ({effect_ids}) AND skill_id NOT IN ({ids}))"))
    out.append(guard(f"NOT EXISTS(SELECT 1 FROM effects WHERE actual_type='CraftEffect' AND actual_id IN ({payload_ids}) AND id NOT IN ({effect_ids}))"))
    buff_payload_ids=','.join(str(r['id']) for r in plan['buff_effects'])
    out.append(guard(f"NOT EXISTS(SELECT 1 FROM effects WHERE actual_type='BuffEffect' AND actual_id IN ({buff_payload_ids}) AND id NOT IN ({effect_ids}))"))
    out.append('-- Explicit inserts start here. No SELECT from a source/template skill.')
    for table in ['tags','skills','craft_effects','buff_effects','effects','skill_effects','tagged_skills','localized_texts']:
        out.append('-- '+table)
        out.extend(insert(table,row) for row in plan[table])
    out += ['DROP TRIGGER _mist_guard_'+table+';' for table in plan]
    out += ['DROP TABLE _mist_craft_assert;','COMMIT;']
    return '\n'.join(out)+'\n'

def generate_name_update(prefix='Crafting: ',suffix=''):
    plan=planned_rows(prefix,suffix)
    skills={row['id']:row for row in plan['skills']}
    expected=[]
    for row in plan['localized_texts']:
        if row['tbl_column_name']!='name':continue
        skill=skills[row['idx']]
        profession=next(name for pid,name,icon,tag in PROFESSIONS if pid==skill['actability_group_id'])
        expected.append((skill['id'],skill['actability_group_id'],skill['consume_lp'],row['id'],skill['name'],prefix+profession+suffix,row['en_us']))
    out=['-- Author: AAmistAI', '-- Add [N labor] to English names of the already imported generic craft bank.', '-- Only localized_texts.en_us name cells change. This also changes cast-bar names.', '-- Run the WHOLE file, stop on first error; safe to rerun. No skills/effects are inserted.', 'BEGIN IMMEDIATE;', 'CREATE TEMP TABLE _mist_name_assert(ok INTEGER CHECK(ok=1));', 'CREATE TEMP TABLE _mist_names(skill_id INTEGER PRIMARY KEY,profession INTEGER,labor INTEGER,locale_id INTEGER,raw_name TEXT,old_name TEXT,new_name TEXT);']
    out.append('INSERT INTO _mist_names VALUES '+','.join('('+','.join(literal(v) for v in row)+')' for row in expected)+';')
    out.append("INSERT OR ROLLBACK INTO _mist_name_assert SELECT CASE WHEN (SELECT COUNT(*) FROM _mist_names n JOIN skills s ON s.id=n.skill_id AND s.name=n.raw_name AND s.consume_lp=n.labor AND s.actability_group_id=n.profession JOIN localized_texts l ON l.id=n.locale_id AND l.idx=n.skill_id AND l.tbl_name='skills' AND l.tbl_column_name='name' WHERE l.en_us IN (n.old_name,n.new_name))=330 AND NOT EXISTS(SELECT 1 FROM _mist_names n JOIN localized_texts l ON l.idx=n.skill_id AND l.tbl_name='skills' AND l.tbl_column_name='name' WHERE l.id<>n.locale_id) THEN 1 ELSE 0 END;")
    for skill_id,profession,labor,locale_id,raw_name,old_name,new_name in expected:
        out.append(f"UPDATE localized_texts SET en_us={literal(new_name)} WHERE id={locale_id} AND idx={skill_id} AND tbl_name='skills' AND tbl_column_name='name' AND en_us IN ({literal(old_name)},{literal(new_name)});")
    out.append("INSERT OR ROLLBACK INTO _mist_name_assert SELECT CASE WHEN (SELECT COUNT(*) FROM _mist_names n JOIN localized_texts l ON l.id=n.locale_id AND l.en_us=n.new_name)=330 THEN 1 ELSE 0 END;")
    out.extend(['DROP TABLE _mist_names;','DROP TABLE _mist_name_assert;','COMMIT;'])
    return '\n'.join(out)+'\n'


def validate(source,sql,prefix,suffix):
    plan=planned_rows(prefix,suffix)
    assert len(PROFILE)==169
    for table,rows in plan.items():
        actual={r[1] for r in source.execute('PRAGMA table_info('+table+')')}
        assert set(rows[0])==actual,(table,actual-set(rows[0]),set(rows[0])-actual)
    with tempfile.TemporaryDirectory(prefix='mist-generic-craft-check-') as folder, closing(sqlite3.connect(str(Path(folder)/'check.sqlite3'))) as db:
        source.backup(db)
        # Fresh-import fixture: strip only planned bank IDs from this disposable copy.
        # The source may already contain the bank after Alchemist imports it.
        for table,rows in reversed(list(plan.items())):
            db.executemany('DELETE FROM '+table+' WHERE id=?',[(row['id'],) for row in rows])
        db.commit()
        tables=['skills','effects','craft_effects','buff_effects','skill_effects','tagged_skills','tags','localized_texts','crafts','craft_materials','craft_products','skill_products','skill_reagents','buffs','tagged_buffs','skill_modifiers']
        def counts():return {t:db.execute('SELECT COUNT(*) FROM '+t).fetchone()[0] for t in tables}
        before=counts();db.executescript(sql);after=counts();db.executescript(sql);assert after==counts()
        for table,rows in plan.items():
            for row in rows:
                got=db.execute('SELECT '+','.join('"'+k+'"' for k in row)+' FROM '+table+' WHERE id=?',(row['id'],)).fetchone()
                assert got==tuple(row.values()),(table,row['id'])
        varying={k for k in PROFILE if len({r[k] for r in plan['skills']})>1}
        assert varying=={'id','name','desc','icon_id','consume_lp','actability_group_id'},varying
        for row in plan['skills']:
            id=row['id']
            assert db.execute('SELECT COUNT(*) FROM skill_effects WHERE skill_id=?',(id,)).fetchone()[0]==2
            assert db.execute('SELECT COUNT(*) FROM tagged_skills WHERE skill_id=?',(id,)).fetchone()[0]==3
            assert db.execute("SELECT COUNT(*) FROM localized_texts WHERE tbl_name='skills' AND idx=?",(id,)).fetchone()[0]==3
            assert db.execute('SELECT comments FROM skills WHERE id=?',(id,)).fetchone()[0]==''
            links=db.execute("SELECT se.effect_id,e.actual_id,ce.wi_id FROM skill_effects se JOIN effects e ON e.id=se.effect_id AND e.actual_type='CraftEffect' JOIN craft_effects ce ON ce.id=e.actual_id WHERE se.skill_id=?",(id,)).fetchall()
            assert len(links)==1 and links[0][2]==PROFESSION_WI[row['actability_group_id']]
            assert db.execute('SELECT COUNT(*) FROM skill_effects WHERE effect_id=?',(links[0][0],)).fetchone()[0]==1
            assert db.execute("SELECT COUNT(*) FROM effects WHERE actual_type='CraftEffect' AND actual_id=?",(links[0][1],)).fetchone()[0]==1
            source_tag,haste_buff=HASTE[row['actability_group_id']]
            haste=db.execute("SELECT se.source_buff_tag_id,se.application_method_id,be.buff_id,be.chance,be.stack,be.ab_level,se.enable,se.chance,se.effect_id,e.actual_id FROM skill_effects se JOIN effects e ON e.id=se.effect_id AND e.actual_type='BuffEffect' JOIN buff_effects be ON be.id=e.actual_id WHERE se.skill_id=?",(id,)).fetchall()
            assert len(haste)==1 and haste[0][:8]==(source_tag,3,haste_buff,100,1,0,'t',100)
            assert db.execute('SELECT COUNT(*) FROM skill_effects WHERE effect_id=?',(haste[0][8],)).fetchone()[0]==1
            assert db.execute("SELECT COUNT(*) FROM effects WHERE actual_type='BuffEffect' AND actual_id=?",(haste[0][9],)).fetchone()[0]==1
            vocation=next(p[3] for p in PROFESSIONS if p[0]==row['actability_group_id'])
            assert db.execute("SELECT COUNT(*) FROM skill_modifiers WHERE owner_type='Buff' AND owner_id=? AND tag_id=? AND skill_attribute_id=4 AND value=-8 AND enable='t'",(haste_buff,vocation)).fetchone()[0]>0
            correct_sources={r[0] for r in db.execute('SELECT buff_id FROM tagged_buffs WHERE tag_id=?',(source_tag,))}
            assert correct_sources
            wrong_sources={r[0] for r in db.execute('SELECT buff_id FROM tagged_buffs WHERE tag_id=?',(1704 if source_tag!=1704 else 1705,))}
            assert wrong_sources and not correct_sources.intersection(wrong_sources)
        # Exercise the name-only migration on the short names from the previous import.
        for row in plan['localized_texts']:
            if row['tbl_column_name']=='name':
                skill=next(item for item in plan['skills'] if item['id']==row['idx'])
                profession=next(name for pid,name,icon,tag in PROFESSIONS if pid==skill['actability_group_id'])
                db.execute('UPDATE localized_texts SET en_us=? WHERE id=?',(prefix+profession+suffix,row['id']))
        db.commit()
        name_patch=generate_name_update(prefix,suffix)
        db.executescript(name_patch);db.executescript(name_patch)
        for table,rows in plan.items():
            for row in rows:
                got=db.execute('SELECT '+','.join('"'+key+'"' for key in row)+' FROM '+table+' WHERE id=?',(row['id'],)).fetchone()
                assert got==tuple(row.values()),(table,row['id'])
        assert db.execute('PRAGMA quick_check').fetchone()[0]=='ok'
        for t in ['crafts','craft_materials','craft_products','skill_products','skill_reagents','buffs','tagged_buffs','skill_modifiers']:assert before[t]==after[t]
        # Reject unrelated collisions for every owned table, not just skills.
        for table in plan:
            row=plan[table][0];key=next(k for k in row if k!='id')
            prior=db.execute('SELECT "'+key+'" FROM '+table+' WHERE id=?',(row['id'],)).fetchone()[0]
            replacement='Unrelated collision' if isinstance(prior,str) else 999999
            db.execute('UPDATE '+table+' SET "'+key+'"=? WHERE id=?',(replacement,row['id']));db.commit()
            try:db.executescript(sql)
            except sqlite3.IntegrityError:pass
            else:raise AssertionError('Collision ignored: '+table)
            assert not db.in_transaction
            db.execute('UPDATE '+table+' SET "'+key+'"=? WHERE id=?',(prior,row['id']));db.commit()
        # The previous private-CraftEffect bank can receive haste additively.
        with closing(sqlite3.connect(str(Path(folder)/'craft-only.sqlite3'))) as prior:
            source.backup(prior)
            for table,rows in reversed(list(plan.items())):
                prior.executemany('DELETE FROM '+table+' WHERE id=?',[(row['id'],) for row in rows])
            prior.commit()
            for table in ['tags','skills','craft_effects','effects','skill_effects','tagged_skills','localized_texts']:
                for row in plan[table]:
                    if table=='effects' and row['actual_type']=='BuffEffect':continue
                    if table=='skill_effects' and row['source_buff_tag_id'] is not None:continue
                    prior.execute(insert(table,row))
            prior.commit()
            before_upgrade={t:prior.execute('SELECT COUNT(*) FROM '+t).fetchone()[0] for t in tables}
            prior.executescript(sql)
            after_upgrade={t:prior.execute('SELECT COUNT(*) FROM '+t).fetchone()[0] for t in tables}
            for table in tables:
                assert after_upgrade[table]-before_upgrade[table]==(330 if table in ['effects','buff_effects','skill_effects'] else 0),table
        # Also verify the name-only patch on the actual imported source, if present.
        source_bank_count=source.execute('SELECT COUNT(*) FROM skills WHERE id IN ('+','.join(str(r['id']) for r in plan['skills'])+')').fetchone()[0]
        if source_bank_count==330:
            with closing(sqlite3.connect(str(Path(folder)/'imported-names.sqlite3'))) as imported:
                source.backup(imported)
                def planned_snapshot():
                    return {(table,row['id']):imported.execute('SELECT '+','.join('"'+key+'"' for key in row)+' FROM '+table+' WHERE id=?',(row['id'],)).fetchone() for table,rows in plan.items() for row in rows}
                original=planned_snapshot()
                imported.executescript(name_patch)
                updated=planned_snapshot()
                for table,rows in plan.items():
                    for row in rows:
                        expected=list(original[(table,row['id'])])
                        if table=='localized_texts' and row['tbl_column_name']=='name':expected[list(row).index('en_us')]=row['en_us']
                        assert updated[(table,row['id'])]==tuple(expected),(table,row['id'])
                imported.executescript(name_patch);assert updated==planned_snapshot()
        db.close()
        return {'added':{t:after[t]-before[t] for t in tables},'skill_fields':169,'varying_skill_fields':sorted(varying),'rerun':'unchanged','quick_check':'ok','collision_guards':'all8 tables rollback','craft_only_upgrade':'only 330 haste links/effects/buff payloads added','name_patch':'330 English name cells updated; rerun unchanged; all other planned fields unchanged','imported_source_bank_skills':source_bank_count}

def main():
    parser=argparse.ArgumentParser();parser.add_argument('--database',type=Path,default=Path('MistBin/Mist_game_data/db/mist_compact.sqlite3'));parser.add_argument('--output',type=Path,default=Path('scripts/sql/add_generic_craft_skills.sql'));parser.add_argument('--name-prefix',default='Crafting: ');parser.add_argument('--name-suffix',default='');parser.add_argument('--validate',action='store_true');args=parser.parse_args()
    sql=generate(args.name_prefix,args.name_suffix);args.output.parent.mkdir(parents=True,exist_ok=True);args.output.write_text(sql,encoding='utf-8')
    patch_output=args.output.with_name('update_generic_craft_skill_names.sql');patch_output.write_text(generate_name_update(args.name_prefix,args.name_suffix),encoding='utf-8')
    if args.validate:
        with sqlite3.connect(args.database.resolve().as_uri()+'?mode=ro',uri=True) as db:print(json.dumps(validate(db,sql,args.name_prefix,args.name_suffix),indent=2))
    print(args.output.resolve())
    print(patch_output.resolve())

if __name__=='__main__':main()
