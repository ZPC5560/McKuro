import 'dart:math' as math;

/// Human-readable projections of the read-only companion snapshot sections.
/// All helpers are pure and never mutate or complete missing data with zero.
class DailyMetric {
  const DailyMetric(this.id, this.name, this.current, this.total);
  final String id;
  final String name;
  final int? current;
  final int? total;
}

class DailySummary {
  const DailySummary({
    required this.roleName,
    required this.level,
    required this.metrics,
  });
  final String? roleName;
  final int? level;
  final List<DailyMetric> metrics;

  DailyMetric? find(String id) {
    for (final metric in metrics) {
      if (metric.id == id) return metric;
    }
    return null;
  }
}

DailySummary readDaily(Object? data) {
  if (data is! Map) return const DailySummary(roleName: null, level: null, metrics: []);
  final metrics = <DailyMetric>[];
  final rawMetrics = data['metrics'];
  if (rawMetrics is List) {
    for (final raw in rawMetrics.whereType<Map>()) {
      final id = raw['id'];
      final name = raw['name'];
      if (id is! String || name is! String) continue;
      metrics.add(
        DailyMetric(
          id,
          name,
          raw['current'] is int ? raw['current'] as int : null,
          raw['total'] is int ? raw['total'] as int : null,
        ),
      );
    }
  }
  final roleName = data['roleName'];
  final level = data['level'];
  return DailySummary(
    roleName: roleName is String && roleName.trim().isNotEmpty ? roleName : null,
    level: level is int ? level : null,
    metrics: metrics,
  );
}

class GachaSummary {
  const GachaSummary({
    required this.totalPulls,
    required this.records,
    required this.fiveStarRecords,
    this.poolPities = const {},
  });
  final int totalPulls;
  final List<GachaRow> records;
  final List<GachaRow> fiveStarRecords;
  final Map<int, int> poolPities;

  int get goldCount {
    var count = 0;
    for (final record in records) {
      if (record.quality == 5) count += record.count;
    }
    return count;
  }

  List<PoolSummary> get pools {
    final byType = <int, PoolSummary>{};
    for (final record in records) {
      final pool = byType.putIfAbsent(
        record.poolType,
        () => PoolSummary(poolType: record.poolType, name: poolName(record.poolType)),
      );
      pool.pulls += record.count;
      if (record.quality == 5) pool.fiveStars += record.count;
      if (record.quality == 4) pool.fourStars += record.count;
    }
    for (final pool in byType.values) {
      pool.lastTime = records
          .where((r) => r.poolType == pool.poolType)
          .map((r) => r.time)
          .fold<String?>(null, (current, time) => current == null ? time : time.compareTo(current) >= 0 ? time : current);
    }
    for (final pool in byType.values) {
      pool.currentPity = poolPities[pool.poolType] ?? _currentPityAfterLastFive(records, pool.poolType);
    }
    final list = byType.values.toList()
      ..sort((a, b) {
        if (a.poolType == 1) return -1;
        if (b.poolType == 1) return 1;
        return b.pulls.compareTo(a.pulls);
      });
    return list;
  }
}

class PoolSummary {
  PoolSummary({required this.poolType, required this.name});
  final int poolType;
  final String name;
  int pulls = 0;
  int fiveStars = 0;
  int fourStars = 0;
  int? currentPity;
  String? lastTime;
}

class GachaRow {
  const GachaRow({
    required this.poolType,
    required this.quality,
    required this.name,
    required this.count,
    required this.time,
    this.pulls,
    this.offBanner,
  });
  final int poolType;
  final int quality;
  final String name;
  final int count;
  final String time;
  /// 本次出金所用的抽数（含本次；仅五星且上游已计算时有值）。
  final int? pulls;
  /// true = 歪，false = UP，null = 不判定（常驻/新手池或 UP 配置不可用）。
  final bool? offBanner;
}

int _currentPityAfterLastFive(List<GachaRow> newestFirst, int poolType) {
  var pity = 0;
  for (final row in newestFirst) {
    if (row.poolType != poolType) continue;
    if (row.quality == 5) return pity;
    pity += row.count;
  }
  return pity;
}

GachaSummary? readGacha(Object? data) {
  if (data is! Map) return null;
  final total = data['totalPulls'];
  final records = <GachaRow>[];
  final rawRecords = data['records'];
  if (rawRecords is List) {
    for (final raw in rawRecords.whereType<Map>()) {
      final name = raw['name'];
      final quality = raw['quality'];
      final poolType = raw['poolType'];
      final count = raw['count'];
      final time = raw['time'];
      if (name is! String || quality is! int || poolType is! int) continue;
      final pullsRaw = raw['pulls'];
      records.add(
        GachaRow(
          poolType: poolType,
          quality: quality,
          name: name,
          count: count is int && count > 0 ? count : 1,
          time: time is String ? time : '',
          pulls: quality == 5 && pullsRaw is int && pullsRaw > 0 ? pullsRaw : null,
          offBanner: quality == 5 && raw['isOffBanner'] is bool ? raw['isOffBanner'] as bool : null,
        ),
      );
    }
  }
  records.sort((a, b) => b.time.compareTo(a.time));
  final poolPities = <int, int>{};
  if (data['pools'] case final List poolList) {
    for (final raw in poolList.whereType<Map>()) {
      if (raw['poolType'] is int && raw['currentPity'] is int) {
        poolPities[raw['poolType'] as int] = raw['currentPity'] as int;
      }
    }
  }
  final summary = GachaSummary(
    totalPulls: total is int ? total : records.fold(0, (sum, r) => sum + r.count),
    records: records,
    fiveStarRecords: records.where((r) => r.quality == 5).toList(),
    poolPities: poolPities,
  );
  return summary;
}

String poolName(int type) {
  switch (type) {
    case 1:
      return '角色活动';
    case 2:
      return '武器活动';
    case 3:
      return '角色常驻';
    case 4:
      return '武器常驻';
    case 5:
      return '新手唤取';
    case 6:
      return '新手自选';
    case 7:
      return '感恩定向';
    case 8:
      return '角色新旅';
    case 9:
      return '武器新旅';
    case 10:
      return '角色联动';
    case 11:
      return '武器联动';
    case 12:
      return '角色忆旅';
    case 13:
      return '武器忆旅';
    default:
      return '卡池 $type';
  }
}

class ChallengeSummary {
  const ChallengeSummary({
    required this.capturedAt,
    required this.modes,
    required this.reason,
  });
  final Object? capturedAt;
  final List<ChallengeModeSummary> modes;
  final String? reason;
}

class ChallengeModeSummary {
  const ChallengeModeSummary({
    required this.label,
    required this.headline,
    required this.detail,
    this.progress,
    this.teams = const [],
  });
  final String label;
  final String headline;
  final String detail;
  final double? progress;
  final List<String> teams;
}

ChallengeSummary readChallenges(Object? section) {
  if (section is! Map) {
    return const ChallengeSummary(capturedAt: null, modes: [], reason: null);
  }
  final data = section['data'];
  final modes = <ChallengeModeSummary>[];
  if (data is List) {
    for (final record in data.whereType<Map>()) {
      final mode = record['mode'];
      final details = record['details'];
      if (mode == 'tower' && details is Map) {
        modes.add(_readTower(details));
      } else if (mode == 'slash' && details is Map) {
        modes.add(_readSlash(details));
      } else if (mode == 'newTower' && details is List) {
        modes.addAll(_readNewTower(details));
      } else if (mode == 'PrisonerCage' || mode == 'Area' || mode == 'Transfinite' || mode == 'Stronghold') {
        modes.add(_readPgr(mode as String, details));
      }
    }
  }
  return ChallengeSummary(
    capturedAt: section['capturedAt'],
    modes: modes,
    reason: section['reason'] is String ? section['reason'] as String : null,
  );
}

ChallengeModeSummary _readTower(Map data) {
  var stars = 0;
  var maxStars = 0;
  var areas = 0;
  final names = <String>[];
  final diffs = data['difficultyList'];
  if (diffs is List) {
    for (final diff in diffs.whereType<Map>()) {
      final areaList = diff['towerAreaList'];
      if (areaList is! List) continue;
      for (final area in areaList.whereType<Map>()) {
        final areaStar = area['star'];
        final areaMax = area['maxStar'];
        if (areaStar is int) stars += areaStar;
        if (areaMax is int) maxStars += areaMax;
        areas++;
        final name = area['areaName'];
        if (name is String && name.isNotEmpty && names.length < 2) names.add(name);
      }
    }
  }
  return ChallengeModeSummary(
    label: '逆境深塔',
    headline: areas == 0 ? '暂无通关记录' : '$stars / $maxStars 星',
    detail: areas == 0
        ? '桌面端尚未缓存深塔数据'
        : '${names.join(' · ')} · $areas 个区域',
    progress: maxStars > 0 ? stars / maxStars : null,
  );
}

ChallengeModeSummary _readSlash(Map data) {
  final entries = <String>[];
  final diffs = data['difficultyList'];
  if (diffs is List) {
    final sorted = diffs.whereType<Map>().toList()
      ..sort((a, b) => (b['allScore'] as int? ?? 0).compareTo(a['allScore'] as int? ?? 0));
    for (final diff in sorted) {
      final score = diff['allScore'];
      final difficulty = diff['difficulty'];
      if (score is int && score > 0) {
        entries.add('${slashName(difficulty)} $score');
      }
    }
  }
  return ChallengeModeSummary(
    label: '冥歌海墟',
    headline: entries.isEmpty ? '暂无积分记录' : entries.first.split(' ').last,
    detail: entries.isEmpty ? '桌面端尚未缓存海墟数据' : entries.join(' · '),
  );
}

String slashName(Object? difficulty) => switch (difficulty) {
  0 => '禁忌海域',
  1 => '再生海域',
  2 => '无尽湍渊',
  _ => '海域',
};

List<ChallengeModeSummary> _readNewTower(List data) {
  final modes = data.whereType<Map>().toList()
    ..sort((a, b) => (b['score'] as int? ?? 0).compareTo(a['score'] as int? ?? 0));
  return [
    for (final mode in modes)
      _newTowerMode(mode),
  ];
}

ChallengeModeSummary _newTowerMode(Map mode) {
  final modeId = mode['modeId'];
  final score = mode['score'];
  final passBoss = mode['passBoss'];
  final bossCount = mode['bossCount'];
  final teams = <String>[];
  final rawTeams = mode['teams'];
  if (rawTeams is List) {
    for (final team in rawTeams.whereType<Map>().take(6)) {
      final teamScore = team['score'];
      if (teamScore is int) teams.add('$teamScore');
    }
  }
  final label = switch (modeId) {
    0 => '稳态协议',
    1 => '奇点扩张',
    _ => '终焉矩阵',
  };
  return ChallengeModeSummary(
    label: '终焉矩阵 · $label',
    headline: score is int ? '$score 分' : '暂无记录',
    detail: [
      if (passBoss is int && bossCount is int) '首领 $passBoss/$bossCount',
      if (mode['rank'] is int) '评级 ${mode['rank']}',
    ].join(' · '),
    progress: passBoss is int && bossCount is int && bossCount > 0 ? passBoss / bossCount : null,
    teams: teams,
  );
}

ChallengeModeSummary _readPgr(String mode, Object? details) {
  final labels = {
    'PrisonerCage': '幻痛囚笼',
    'Area': '纷争战区',
    'Transfinite': '历战映射',
    'Stronghold': '诺曼矿区',
  };
  var progressValue = 0;
  var score = 0;
  final list = <String>[];
  if (details is Map) {
    final process = details['process'];
    if (process is int) progressValue = process;
    final totalPoint = details['totalPoint'];
    if (totalPoint is int) score = totalPoint;
    for (final key in const ['areaInfo', 'stageInfoList', 'bossFightInfoList']) {
      final value = details[key];
      if (value is List) {
        for (final item in value.whereType<Map>()) {
          final name = item['stageName'] ?? item['name'] ?? item['areaName'];
          final valueScore = item['score'] ?? item['point'];
          if (name is String && valueScore is int) list.add('$name $valueScore');
        }
      }
    }
  }
  return ChallengeModeSummary(
    label: labels[mode] ?? mode,
    headline: score > 0 ? '$score 分' : progressValue > 0 ? '$progressValue 积分' : '暂无记录',
    detail: list.isEmpty ? '通常需打开桌面端挑战页后刷新' : list.take(3).join(' · '),
  );
}

class PlayTimeSummary {
  const PlayTimeSummary({
    required this.sessionCount,
    required this.totalSeconds,
    required this.firstSessionAt,
    required this.lastSessionAt,
  });
  final int sessionCount;
  final int totalSeconds;
  final String firstSessionAt;
  final String lastSessionAt;

  String get durationText {
    if (totalSeconds <= 0) return '0 分钟';
    if (totalSeconds < 3600) return '${(totalSeconds / 60).round()} 分钟';
    final hours = totalSeconds ~/ 3600;
    final minutes = (totalSeconds % 3600) ~/ 60;
    return minutes == 0 ? '$hours 小时' : '$hours 小时 $minutes 分钟';
  }
}

PlayTimeSummary? readPlayTime(Object? data) {
  if (data is! Map) return null;
  return PlayTimeSummary(
    sessionCount: data['sessionCount'] is int ? data['sessionCount'] as int : 0,
    totalSeconds: data['totalSeconds'] is num ? (data['totalSeconds'] as num).toInt() : 0,
    firstSessionAt: data['firstSessionAt'] is String ? data['firstSessionAt'] as String : '',
    lastSessionAt: data['lastSessionAt'] is String ? data['lastSessionAt'] as String : '',
  );
}

String compactNumber(int n) {
  final s = n.toString();
  final b = StringBuffer();
  for (var i = 0; i < s.length; i++) {
    if (i > 0 && (s.length - i) % 3 == 0) b.write(',');
    b.write(s[i]);
  }
  return b.toString();
}

String formatDuration(PlayTimeSummary summary) => summary.durationText;

String formatShortDate(Object? value) {
  if (value == null) return '';
  final date = DateTime.tryParse(value.toString())?.toLocal();
  if (date == null) return value.toString();
  return '${date.month}月${date.day}日';
}

String qualityLabel(int quality) => switch (quality) {
  5 => '五星',
  4 => '四星',
  3 => '三星',
  _ => '$quality 星',
};

double? progressFraction(int? current, int? total) {
  if (current == null || total == null || total <= 0) return null;
  return math.min(1.0, math.max(0.0, current / total));
}

/// Picks the top N important stats for the compact hero block while preserving
/// the complete [roleAttributeList] for the detailed panel section.
List<Map<String, dynamic>> keyStats(List<Map<String, dynamic>> attributes, int limit) {
  const priority = [
    '生命',
    '攻击',
    '防御',
    '暴击',
    '暴击伤害',
    '共鸣效率',
  ];
  final selected = <Map<String, dynamic>>[];
  for (final name in priority) {
    for (final attr in attributes) {
      if (attr['attributeName'] == name) {
        selected.add(attr);
        break;
      }
    }
  }
  for (final attr in attributes) {
    if (selected.length >= limit) break;
    if (!selected.contains(attr)) selected.add(attr);
  }
  return selected.take(limit).toList();
}
