import 'dart:async';
import 'dart:convert';
import 'package:http/http.dart' as http;
import 'game_images.dart';

class GuideTeamMismatch implements Exception {}

// IDs come only from the public catalogue and its article list. Neither client
// accepts a player snapshot, account token, search string or arbitrary URL.
class GuideRole {
  final String name;
  final String _id;
  final List<String> traits;
  final String? portrait;
  final String? illustration;
  const GuideRole._(
    this.name,
    this._id,
    this.traits,
    this.portrait,
    this.illustration,
  );
}

typedef GuideItem = ({String name, String? icon});
typedef GuideSkill = ({String name, String? icon, String? type});

class GuideEcho {
  final GuideItem? main;
  final List<GuideItem> sets;
  final List<String> stats;
  const GuideEcho(this.main, this.sets, this.stats);

  String get summary => [
    if (main != null) '主声骸 ${main!.name}',
    if (sets.isNotEmpty) sets.map((v) => v.name).join(' + '),
    if (stats.isNotEmpty) stats.join(' · '),
  ].join('\n');
}

// Public rolePlays labels, cross-checked against the game's combat styles.
// Do not turn unknown icons into inferred skills or buffs.
const _styles = {
  '1': '生存治疗',
  '2': '主力输出',
  '3': '快速协奏',
  '4': '普攻伤害',
  '5': '重击伤害',
  '6': '共鸣技能伤害',
  '7': '共鸣解放伤害',
  '8': '牵引',
  '9': '协同攻击',
  '11': '共鸣解放充能',
  '13': '伤害加深',
  '14': '湮灭伤害加深',
  '15': '气动伤害加深',
  '16': '导电伤害加深',
  '17': '热熔伤害加深',
  '18': '冷凝伤害加深',
  '19': '衍射伤害加深',
  '20': '普攻伤害加深',
  '21': '重击伤害加深',
  '22': '共鸣技能伤害加深',
  '23': '共鸣解放伤害加深',
  '31': '协同攻击伤害加深',
  '32': '声骸技能伤害加深',
  '37': '声骸技能伤害',
};

class GuideArticle {
  final GuideRole role;
  final int _id;
  final String title;
  final String? author;
  final DateTime? updated;
  const GuideArticle._(
    this.role,
    this._id,
    this.title,
    this.author,
    this.updated,
  );
  Uri get source => Uri.https('mcguide.kurogames.com', '/', {
    'role_id': role._id,
    'strategy_id': '$_id',
  });
}

class McGuide {
  McGuide({http.Client? client}) : _client = client ?? http.Client();
  final http.Client _client;
  List<GuideRole>? _catalogue;

  void close() => _client.close();

  Future<Object> _get(String path, [Map<String, String>? params]) async {
    final url = Uri.https('guide-server.aki-game.com', path, params);
    final request = http.Request('GET', url)
      ..followRedirects = false
      ..headers.addAll({
        'Accept': 'application/json',
        'x-language': 'zh-Hans',
        'Origin': 'https://mcguide.kurogames.com',
        'Referer': 'https://mcguide.kurogames.com/',
      });
    final response = await _client
        .send(request)
        .timeout(const Duration(seconds: 12));
    final bytes = await response.stream
        .fold<List<int>>(<int>[], (buffer, chunk) {
          if (response.statusCode != 200 ||
              buffer.length + chunk.length > 2 * 1024 * 1024) {
            throw const FormatException('攻略站响应不可用');
          }
          return buffer..addAll(chunk);
        })
        .timeout(const Duration(seconds: 12));
    if (jsonDecode(utf8.decode(bytes)) case {
      'code': 200,
      'data': final Object data,
    }) {
      return data;
    }
    throw const FormatException('攻略站未返回有效数据');
  }

  Future<List<GuideRole>> catalogue({bool refresh = false}) async {
    if (!refresh && _catalogue != null) return _catalogue!;
    final roles = <GuideRole>[];
    for (final row in _rows(await _get('/role/avatar/list'))) {
      final id = row['roleGbId'];
      final name = _name(row);
      if (id is String &&
          RegExp(r'^[1-9]\d{3}$').hasMatch(id) &&
          name != null) {
        roles.add(
          GuideRole._(
            name,
            id,
            [
              for (final tag in _rows(row['rolePlays']))
                if (_styles[tag['gbId']] case final String label) label,
            ],
            guideImage(row['cardPictureUrl']),
            guideImage(row['illustrationPictureUrl']),
          ),
        );
      }
    }
    if (roles.isEmpty) throw const FormatException('攻略站未返回角色');
    return _catalogue = List.unmodifiable(roles);
  }

  Future<List<GuideArticle>> articles(GuideRole role) async {
    final rows =
        _rows(await _get('/introduction/list', {'roleGbId': role._id}))
            .where(
              (r) =>
                  r['role']?['roleGbId'] == role._id && r['likeCount'] is int,
            )
            .toList()
          ..sort((a, b) => (b['likeCount'] as int).compareTo(a['likeCount']));
    final list = <GuideArticle>[];
    for (final item in rows) {
      final text = _chinese(item['texts']);
      final title = _text(text?['introductionName']);
      final id = item['id'];
      if (title == null || id is! int || id < 1 || id > 99999999) continue;
      final time = item['modifiedAt'];
      list.add(
        GuideArticle._(
          role,
          id,
          title,
          _text(text?['introductionSource']),
          time is int && time > 0
              ? DateTime.fromMillisecondsSinceEpoch(time * 1000)
              : null,
        ),
      );
    }
    return list;
  }

  Future<List<GuidePlan>> plans(GuideArticle article) async {
    final data = await _get('/introduction/info', {
      'roleGbId': article.role._id,
      'id': '${article._id}',
    });
    if (data is! Map ||
        data['id'] != article._id ||
        data['role']?['roleGbId'] != article.role._id ||
        _name(data['role']) != article.role.name) {
      throw const FormatException('攻略与所选角色不一致');
    }
    final teams = data['teammate'];
    final echoes = data['echo'];
    final teamModes = _rows(teams?['modeTeammateRecommends']);
    final echoModes = _rows(echoes?['modeEchoRecommends']);
    final modes = <Object?, String?>{};
    for (final row in [...teamModes, ...echoModes]) {
      final id = row['roleModeId'];
      if (id == null) continue;
      final label = _name(row['roleMode']);
      if (label == null) throw const FormatException('缺少共鸣模态名称');
      modes[id] = label;
    }
    if (modes.isEmpty) modes[null] = null;
    final skills = <String, int>{};
    final skillArt = <String, GuideItem>{};
    final otherSkills = <GuideSkill>[];
    void addOther(Map skill) {
      if (_item(skill) case final GuideItem item) {
        otherSkills.add((
          name: item.name,
          icon: item.icon,
          type: _name(skill['skillType']),
        ));
      }
    }

    for (final skill in _rows(data['roleSkill']?['addPointTarget'])) {
      final type = _name(skill['skillType']);
      final level = int.tryParse('${skill['recommendLevel']}');
      if (type != null && level != null && level > 0 && level <= 10) {
        skills[type] = level;
        if (_item(skill) case final GuideItem item) skillArt[type] = item;
      } else {
        addOther(skill);
      }
    }
    final keynote = _rows(data['roleSkill']?['keynoteSkills']);
    for (final skill in keynote) {
      addOther(skill);
    }
    if (keynote.isEmpty) {
      if (data['roleSkill']?['keynoteSkill'] case final Map skill) {
        addOther(skill);
      }
    }
    for (final skill in _rows(data['roleSkill']?['fixedSkills'])) {
      addOther(skill);
    }
    final stats = <String, String>{};
    for (final stat in _rows(data['roleAttribute']?['items'])) {
      final name = _name(stat);
      final amount = '${stat['recommendAmount']}';
      if (name != null &&
          RegExp(r'^\d{1,5}(?:\.\d{1,3})?%?$').hasMatch(amount)) {
        stats[name] = amount;
      }
    }
    final plans = <GuidePlan>[];
    final roles = await catalogue();
    for (final mode in modes.entries) {
      // Do not silently combine a different mode's slots with this build.
      final team = teamModes.isEmpty
          ? teams
          : teamModes.where((m) => m['roleModeId'] == mode.key).firstOrNull;
      final gear = echoModes.isEmpty
          ? echoes
          : echoModes.where((m) => m['roleModeId'] == mode.key).firstOrNull;
      final slots = [
        for (final slot in _rows(team?['items']).take(2))
          if (_name(slot['main']) case final String main)
            {main, ..._names(slot['spares'])}.toList(),
      ];
      final sets = <GuideEcho>[];
      final members = {article.role.name, ...slots.expand((s) => s)};
      for (final key in ['main', 'spare']) {
        if (gear?[key] case final Map build) {
          final echo = _echo(build);
          if (echo.summary.isNotEmpty &&
              !sets.any((s) => s.summary == echo.summary)) {
            sets.add(echo);
          }
        }
      }
      plans.add(
        GuidePlan(
          article: article,
          mode: mode.value,
          slots: slots,
          styles: {
            for (final role in roles)
              if (members.contains(role.name) && role.traits.isNotEmpty)
                role.name: role.traits,
          },
          portraits: {
            for (final role in roles)
              if (members.contains(role.name)) role.name: role.portrait,
          },
          weapons: _rows(data['weapon']?['items']).map(_item).nonNulls.toList(),
          echoes: sets,
          stats: stats,
          skills: skills,
          skillArt: skillArt,
          otherSkills: otherSkills,
          combo: _text(_chinese(data['role']['texts'])?['skillDisplay']),
        ),
      );
    }
    return plans;
  }
}

Iterable<Map> _rows(Object? v) => v is List ? v.whereType<Map>() : const [];
Map? _chinese(Object? rows) =>
    _rows(rows).where((t) => t['language'] == 'zh-Hans').firstOrNull;
String? _text(Object? value) =>
    value is String && value.trim().isNotEmpty ? value.trim() : null;

// Only short game labels and numeric targets may enter model context.
String? _name(Object? obj) {
  if (obj is! Map) return null;
  final label = _text(_chinese(obj['texts'])?['name']);
  if (label == null ||
      !RegExp(
        r'^[\u3400-\u9fffA-Za-z0-9 ·•Ⅰ-Ⅹ＋+%％.,，、（）()「」【】“”‘’《》…。—～！!？?\-]{1,40}$',
      ).hasMatch(label)) {
    return null;
  }
  return label;
}

List<String> _names(Object? rows) => _rows(rows).map(_name).nonNulls.toList();

GuideItem? _item(Object? row) {
  final name = _name(row);
  if (name == null || row is! Map) return null;
  return (name: name, icon: guideImage(row['pictureUrl']));
}

GuideEcho _echo(Map build) {
  final sets = <String, ({int count, String? icon})>{};
  for (final effect in _rows(build['echoSetEffects'])) {
    final name = _name(effect);
    final size = effect['echoSet'];
    if (name != null &&
        size is int &&
        size >= 1 &&
        size <= 5 &&
        (!sets.containsKey(name) || sets[name]!.count < size)) {
      sets[name] = (count: size, icon: guideImage(effect['pictureUrl']));
    }
  }
  final props = <String>[];
  for (final row in _rows(build['echoAttributes'])) {
    final stat = _name(row['attribute']);
    final cost = row['cost'];
    if (stat != null && const [1, 3, 4].contains(cost)) {
      props.add('$cost 费 $stat');
    }
  }
  return GuideEcho(_item(build['echoProps']), [
    for (final entry in sets.entries)
      (name: '${entry.key} × ${entry.value.count}', icon: entry.value.icon),
  ], props);
}

class GuidePlan {
  final GuideArticle article;
  final String? mode;
  final List<List<String>> slots;
  final Map<String, List<String>> styles;
  final Map<String, String?> portraits;
  final List<GuideItem> weapons;
  final List<GuideEcho> echoes;
  final Map<String, int> skills;
  final Map<String, GuideItem> skillArt;
  final List<GuideSkill> otherSkills;
  final Map<String, String> stats;
  final String? combo;

  const GuidePlan({
    required this.article,
    required this.mode,
    required this.slots,
    required this.styles,
    required this.portraits,
    required this.weapons,
    required this.echoes,
    required this.skills,
    required this.skillArt,
    required this.otherSkills,
    required this.stats,
    required this.combo,
  });

  String get name => article.role.name;

  List<String>? get suggested => match({name, ...slots.expand((s) => s)});

  List<String> reasons(List<String> pair) {
    final members = [name, ...pair];
    final notes = <String>[];
    for (final source in members) {
      final traits = styles[source];
      if (traits == null) continue;
      for (final target in members) {
        if (source == target) continue;
        for (final type in [
          '普攻伤害',
          '重击伤害',
          '共鸣技能伤害',
          '共鸣解放伤害',
          '声骸技能伤害',
          '协同攻击',
        ]) {
          final boost = type == '协同攻击' ? '协同攻击伤害加深' : '$type加深';
          if (traits.contains(boost) &&
              styles[target]?.contains(type) == true) {
            notes.add('$source的$boost可配合$target的$type');
          }
        }
      }
      if (traits.contains('生存治疗')) notes.add('$source可提供生存支持');
    }
    return notes;
  }

  // Optimize for a complete team, then prefer the author's first choices.
  // Two forms of Rover cannot occupy both places.
  List<String>? match(Set<String> roster) {
    if (slots.length != 2 || !roster.contains(name)) return null;
    String identity(String role) => role.startsWith('漂泊者·') ? '漂泊者' : role;
    List<String>? best;
    for (final a in slots[0].where(roster.contains)) {
      for (final b in slots[1].where(roster.contains)) {
        if ({identity(name), identity(a), identity(b)}.length != 3) continue;
        if (best == null ||
            (best[0] != slots[0].first &&
                best[1] != slots[1].first &&
                (a == slots[0].first || b == slots[1].first))) {
          best = [a, b];
        }
      }
    }
    return best;
  }
}

/// The public guide is matched locally, after selecting a single game profile.
class GuideFit {
  final GuidePlan plan;
  final available = <String>{};
  final skills = <String, int>{};
  final stats = <String, String>{};
  String? weapon;

  GuideFit(this.plan, Iterable<Map> roles) {
    final candidates = {plan.name, ...plan.slots.expand((s) => s)};
    for (final role in roles) {
      final name = role['name'];
      if (name is! String || !candidates.contains(name)) continue;
      available.add(name);
      if (name != plan.name) continue;
      weapon =
          _text(role['weapon']?['武器名称']) ??
          _text(role['weapon']?['weaponName']) ??
          _text(role['weapon']?['weapon']?['weaponName']);
      for (final entry in _rows(role['skills'])) {
        final type = entry['skill']?['type'];
        final level = entry['level'];
        if (type is String && plan.skills.containsKey(type) && level is int) {
          skills[type] = level;
        }
      }
      for (final entry in _rows(role['attributes'])) {
        final stat = entry['attributeName'];
        if (stat is String &&
            plan.stats.containsKey(stat) &&
            entry['attributeValue'] != null) {
          stats[stat] = entry['attributeValue'].toString();
        }
      }
    }
  }

  List<String>? get team => plan.match(available);

  List<String> get skillGaps => [
    for (final e in skills.entries)
      if (e.value < plan.skills[e.key]!)
        '${e.key} ${e.value} → ${plan.skills[e.key]}',
  ];

  Map<String, Object> get evidence => {
    '角色': plan.name,
    if (plan.mode != null) '模态': plan.mode!,
    '攻略作者建议': {'技能目标': plan.skills, '参考面板': plan.stats},
    '本地同步记录': {
      if (team case final List<String> pair) ...{
        '可组队友': pair,
        '队内定位': {
          for (final member in [plan.name, ...pair])
            if (plan.styles.containsKey(member)) member: plan.styles[member],
        },
        '配合依据': plan.reasons(pair),
      },
      if (skills.isNotEmpty) '当前技能': skills,
      if (stats.isNotEmpty) '当前面板': stats,
      if (skillGaps.isNotEmpty) '低于攻略目标的技能': skillGaps,
    },
  };
}
