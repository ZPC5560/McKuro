/// Only this projection of the selected snapshot is available to model tools.
/// Names of players, identity keys and credentials are used solely to block text.
class AdvisorContext {
  final _private = <String>{};
  final roles = <Map<String, dynamic>>[];
  final challenges = <Map<String, dynamic>>[];
  final String? game;

  AdvisorContext({
    required String? gameId,
    required Iterable<Map<String, dynamic>> accounts,
    required Map<String, dynamic>? selected,
    Iterable<String> secrets = const [],
  }) : game = switch (gameId) {
         'waves' => '鸣潮',
         'punish' => '战双帕弥什',
         _ => null,
       } {
    void protect(Object? value) {
      if (value is! String) return;
      final term = _normalize(value);
      if (term.isNotEmpty) _private.add(term);
    }

    for (final secret in secrets) {
      protect(secret);
    }
    for (final account in {...accounts, ?selected}) {
      for (final field in [
        'name',
        'key',
        'playerId',
        'serverId',
        'userId',
        'mobile',
        'token',
        'did',
      ]) {
        protect(account[field]);
      }
      if (account['daily'] case {'data': {'roleName': final name}}) {
        protect(name);
      }
      if (account['key'] case final String key) {
        for (final piece in key.split(':').skip(1)) {
          for (final value in Uri.decodeComponent(
            piece,
          ).split(RegExp(r'[:/|]'))) {
            if (value.length >= 4 &&
                !const ['local', 'player', 'legacy'].contains(value)) {
              protect(value);
            }
          }
        }
      }
    }
    if (game == null || selected == null) return;
    if (selected['roles'] case {
      'status': 'available',
      'data': final List roster,
    }) {
      for (final role in roster.whereType<Map>()) {
        final projected = _fields(role, 'role');
        if (projected['name'] == null) {
          if (role['name'] is! String || (role['name'] as String).isEmpty) {
            continue;
          }
          projected['name'] = '匿名角色 ${roles.length + 1}';
        }
        if (projected['name'] == '漂泊者' && projected['element'] != null) {
          projected['name'] = '漂泊者·${projected['element']}';
        }
        if (gameId == 'waves') {
          if (projected['weapon'] case final Map weapon) {
            if (weapon.remove('weapon') case final Map item) {
              if (item['weaponName'] != null) {
                weapon['武器名称'] = item['weaponName'];
              }
              if (item['weaponStarLevel'] != null) {
                weapon['固定稀有度'] = item['weaponStarLevel'];
              }
            }
          }
          if (projected['chains'] case final List chains) {
            projected.remove('chains');
            if (chains.isNotEmpty &&
                chains.every((c) => c['unlocked'] is bool)) {
              projected['已解锁共鸣链数'] = chains
                  .where((c) => c['unlocked'] == true)
                  .length;
            }
          }
          if (projected['echoes'] case final List echoes) {
            for (final echo in echoes.whereType<Map>()) {
              if (echo.remove('phantomProp') case {'name': final String name}) {
                echo['声骸单件'] = name;
              }
              if (echo.remove('fetterDetail') case {
                'name': final String name,
              }) {
                echo['合鸣套装'] = name;
              }
            }
          }
        }
        roles.add(projected);
        final id = role['id'];
        if (id is String) _characters[id] = projected['name'] as String;
      }
    }
    if (selected['challenges'] case {
      'status': 'available',
      'data': final List records,
    }) {
      for (final record in records.whereType<Map>()) {
        final mode = _modes[record['mode']];
        if (mode == null) continue;
        final data = _project(record['details'], mode.$2);
        if (data != null) challenges.add({'mode': mode.$1, 'details': data});
      }
    }
  }

  final _characters = <String, String>{};
  static const _modes = {
    'tower': ('逆境深塔', 'tower'),
    'slash': ('冥歌海墟', 'slash'),
    'newTower': ('终焉矩阵历史', 'matrix'),
    'PrisonerCage': ('幻痛囚笼', 'pgr'),
    'Area': ('纷争战区', 'pgr'),
    'Transfinite': ('历战映射', 'pgr'),
    'Stronghold': ('诺曼矿区', 'pgr'),
  };

  static String _normalize(String text) => text
      .toLowerCase()
      .replaceAllMapped(
        RegExp(r'[０-９]'),
        (m) => String.fromCharCode(m[0]!.codeUnitAt(0) - 0xfee0),
      )
      .replaceAll(RegExp(r'[\s\u200b-\u200f\ufeff]'), '');
  static final _sensitive = RegExp(
    r'(?:\d[-._]?){6}|[\w.+-]+@[\w.-]+|'
    r'bearer[a-z0-9._-]+|(?:uid|user_?id|player_?id|device_?id|server_?id|did|devcode|token|api[_-]?key|手机号|验证码|昵称|用户名|账号|配对码|特征码)(?:[:：=]|是|为|叫)',
    caseSensitive: false,
  );

  bool blocks(String text) {
    final value = _normalize(text);
    return _sensitive.hasMatch(value) ||
        RegExp(r'[a-zA-Z0-9_-]{26,}').hasMatch(text) ||
        _private.any(value.contains);
  }

  // A key is allowed only at its declared position. New fields and free-form
  // descriptions, URLs, source metadata and internal IDs never pass through.
  static const _structure = <String, Map<String, String>>{
    'role': {
      'weapon': 'weapon',
      'echoes': 'echo',
      'skills': 'skillLevel',
      'attributes': 'prop',
      'chains': 'chain',
      'details': 'frame',
    },
    'weapon': {'weapon': 'gear', 'resonanceList': 'gear'},
    'echo': {
      'phantomProp': 'gear',
      'fetterDetail': 'gear',
      'mainProps': 'prop',
      'subProps': 'prop',
    },
    'skillLevel': {'skill': 'skill'},
    'frame': {'body': 'body', 'partner': 'partner', 'chipSuitList': 'gear'},
    'partner': {'partner': 'gear'},
    'tower': {'difficultyList': 'towerDifficulty'},
    'towerDifficulty': {'towerAreaList': 'area'},
    'area': {'floorList': 'floor'},
    'floor': {'roleList': 'team'},
    'slash': {'difficultyList': 'slashDifficulty'},
    'slashDifficulty': {'challengeList': 'stage'},
    'stage': {'halfList': 'half'},
    'half': {'roleList': 'team'},
    'matrix': {'teams': 'matrixTeam'},
    'matrixTeam': {'roleList': 'team', 'buffs': 'buff'},
    'pgr': {
      'prisonerCage': 'fight',
      'areaInfo': 'fight',
      'fightHardZone': 'boss',
      'groupList': 'group',
      'characterList': 'body',
    },
    'fight': {'bossFightInfoList': 'boss', 'stageFightInfoList': 'pgrStage'},
    'boss': {'boss': 'gear', 'stageInfoList': 'pgrStage'},
  };

  static const _values = <String, Set<String>>{
    'role': {'name', 'level', 'rarity', 'element'},
    'weapon': {'name', 'level', 'breach', 'resonLevel', 'overRunLevel'},
    'gear': {
      'name',
      'weaponName',
      'weaponStarLevel',
      'weaponEffectName',
      'quality',
      'cost',
      'num',
    },
    'echo': {'level', 'cost', 'quality'},
    'skillLevel': {'level'},
    'skill': {'name', 'type'},
    'prop': {'attributeName', 'attributeValue', 'level', 'valid'},
    'chain': {'order', 'name', 'unlocked'},
    'frame': {'grade', 'level', 'fightAbility', 'career', 'element'},
    'body': {'bodyName', 'grade', 'level', 'fightAbility', 'career', 'element'},
    'partner': {'level', 'grade'},
    'towerDifficulty': {'difficulty', 'difficultyName'},
    'area': {'areaName', 'star', 'maxStar'},
    'floor': {'floor', 'star'},
    'slashDifficulty': {'difficulty', 'allScore', 'maxScore'},
    'stage': {'challengeName', 'rank', 'score'},
    'half': {'score', 'buffName'},
    'matrix': {
      'modeId',
      'score',
      'passBoss',
      'bossCount',
      'round',
      'rank',
      'hasRecord',
    },
    'matrixTeam': {'round', 'score', 'passBoss', 'bossCount'},
    'buff': {'buffName'},
    'pgr': {
      'isOpen',
      'isUnlock',
      'challengeArea',
      'challengeLevel',
      'groupName',
      'groupLevel',
      'process',
      'operatorCount',
    },
    'fight': {'totalPoint', 'totalChallengeTimes'},
    'group': {'groupName', 'pass', 'isUnlock'},
    'boss': {'totalPoint'},
    'pgrStage': {'stageName', 'point'},
  };

  static const _text = {
    'name',
    'element',
    'weaponName',
    'weaponEffectName',
    'type',
    'attributeName',
    'grade',
    'bodyName',
    'career',
    'difficultyName',
    'areaName',
    'challengeName',
    'rank',
    'buffName',
    'challengeArea',
    'challengeLevel',
    'groupName',
    'groupLevel',
    'stageName',
  };
  static final _number = RegExp(r'^[+\-]?[0-9]{1,5}(?:\.[0-9]{1,4})?[%％]?$');
  static final _label = RegExp(
    r'^[\u3400-\u9fffA-Za-z0-9 ·•Ⅰ-Ⅹ＋+%％.,，、（）()「」【】！!？?\-]{1,40}$',
  );
  Object? _project(Object? value, String kind) {
    if (value is List) {
      final items = value
          .whereType<Map>()
          .map((item) => _project(item, kind))
          .nonNulls
          .toList();
      return items.isEmpty ? null : items;
    }
    if (value is! Map) return null;
    if (kind == 'team') {
      final roleId = value['roleId'];
      return roleId == null ? null : _characters[roleId.toString()];
    }
    final result = _fields(value, kind);
    return result.isEmpty ? null : result;
  }

  Map<String, dynamic> _fields(Map raw, String kind) {
    final result = <String, dynamic>{};
    for (final key in _values[kind] ?? const <String>{}) {
      final v = raw[key];
      if (v is String && !blocks(v)) {
        if (_text.contains(key) && _label.hasMatch(v) ||
            key == 'attributeValue' && _number.hasMatch(v)) {
          result[key] = v;
        }
      } else if (v is bool &&
          const {
            'valid',
            'unlocked',
            'hasRecord',
            'pass',
            'isOpen',
            'isUnlock',
          }.contains(key)) {
        result[key] = v;
      } else if (v is num &&
          v.isFinite &&
          v >= 0 &&
          (!_text.contains(key) || key == 'rank') &&
          !_private.contains(v.toString())) {
        final score = const {
          'point',
          'score',
          'maxScore',
          'allScore',
          'totalPoint',
        }.contains(key);
        if (v < (score ? 100000000 : 100000)) result[key] = v;
      }
    }
    for (final item
        in _structure[kind]?.entries ?? const <MapEntry<String, String>>[]) {
      final v = _project(raw[item.key], item.value);
      if (v != null) result[item.key] = v;
    }
    return result;
  }

  Map<String, dynamic> summary() => {
    'game': game,
    'roles': [
      for (final role in roles)
        {
          for (final key in ['name', 'level', 'rarity', 'element'])
            if (role.containsKey(key)) key: role[key],
        },
    ],
    'withBuild': [
      for (final role in roles)
        if (role.containsKey('weapon') ||
            role.containsKey('skills') ||
            role['details']?['body'] != null)
          role['name'],
    ],
    'challenges': [for (final record in challenges) _totals(record)],
  };

  // Compute totals here so the model need not add stars across areas or confuse modes.
  static Map<String, dynamic> _totals(Map<String, dynamic> record) {
    final mode = record['mode'];
    final results = <Map<String, dynamic>>[];
    if (record['details'] case {'difficultyList': final List levels}) {
      for (final level in levels.whereType<Map>()) {
        if (level case {
          'difficultyName': final String name,
          'towerAreaList': final List areas,
        }) {
          if (areas.isEmpty ||
              !areas.every(
                (a) => a is Map && a['star'] is int && a['maxStar'] is int,
              )) {
            continue;
          }
          results.add({
            '难度': name,
            '已获星数': areas.fold<int>(0, (sum, a) => sum + (a['star'] as int)),
            '总星数': areas.fold<int>(0, (sum, a) => sum + (a['maxStar'] as int)),
          });
        } else if (level case {
          'difficulty': final int index,
          'allScore': final int score,
        }) {
          const stages = ['禁忌海域', '再生海域', '无尽湍渊'];
          if (index >= 0 && index < stages.length) {
            results.add({'难度': stages[index], '积分': score});
          }
        }
      }
    }
    return {'mode': mode, if (results.isNotEmpty) '成绩': results};
  }

  // Keep per-Echo values for explicit build queries. During a review the
  // only stat values should be the character's totals, not individual rolls.
  static Map<String, dynamic> reviewBuild(Map<String, dynamic> role) {
    final echoes = role['echoes'];
    if (echoes is! List) return role;
    final counts = <String, int>{};
    for (final echo in echoes) {
      if (echo['合鸣套装'] case final String set) {
        counts.update(set, (count) => count + 1, ifAbsent: () => 1);
      }
    }
    return {
      ...role,
      'echoes': [
        for (final item in echoes)
          {
            for (final key in ['level', 'cost', 'quality'])
              if (item.containsKey(key)) key: item[key],
            if (item['mainProps'] case final List props)
              '主词条': [
                for (final prop in props)
                  if (prop['attributeName'] case final String name) name,
              ],
          },
      ],
      '合鸣套装件数': [
        for (final entry in counts.entries)
          {'套装': entry.key, '件数': entry.value},
      ],
    };
  }

  String challengeReport() {
    final rows = <String>[];
    for (final record in challenges) {
      final totals = _totals(record);
      if (totals['成绩'] case final List entries) {
        final values = [
          for (final e in entries)
            if (e.containsKey('积分'))
              '${e['难度']} ${e['积分']} 分'
            else
              '${e['难度']} ${e['已获星数']}/${e['总星数']} 星',
        ];
        rows.add('**${totals['mode']}**  \n${values.join(' · ')}');
      }
    }
    return rows.join('\n\n');
  }

  // Only send team compositions, individual floors and stages on a mode-specific request.
  List<Map<String, dynamic>> challengeSummary() => [
    for (final record in challenges)
      {'mode': record['mode'], 'details': _scores(record['details'])},
  ];

  static Object? _scores(Object? value) {
    if (value is List) return value.map(_scores).toList();
    if (value is! Map) return value;
    return {
      for (final key in [
        'difficultyList',
        'difficulty',
        'difficultyName',
        'towerAreaList',
        'areaName',
        'star',
        'maxStar',
        'allScore',
        'maxScore',
        'modeId',
        'score',
        'passBoss',
        'bossCount',
        'round',
        'rank',
        'hasRecord',
        'prisonerCage',
        'areaInfo',
        'fightHardZone',
        'totalPoint',
        'totalChallengeTimes',
        'process',
        'operatorCount',
        'challengeLevel',
        'groupLevel',
        'groupName',
        'isUnlock',
        'isOpen',
      ])
        if (value.containsKey(key)) key: _scores(value[key]),
    };
  }
}
