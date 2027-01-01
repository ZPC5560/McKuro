import 'dart:convert';
import 'dart:io';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:path_provider/path_provider.dart';
import '../models/app_models.dart';

class LocalStore {
  final FlutterSecureStorage _secure = const FlutterSecureStorage();

  Future<AppSettings> loadSettings() async {
    final raw = await _secure.read(key: 'settings');
    return raw == null
        ? const AppSettings()
        : AppSettings.fromJson(jsonDecode(raw) as Map<String, dynamic>);
  }

  Future<void> saveSettings(AppSettings value) =>
      _secure.write(key: 'settings', value: jsonEncode(value.toJson()));
  Future<PairedDesktop?> loadDesktop() async {
    final raw = await _secure.read(key: 'desktop');
    return raw == null
        ? null
        : PairedDesktop.fromJson(jsonDecode(raw) as Map<String, dynamic>);
  }

  Future<void> saveDesktop(PairedDesktop? value) => value == null
      ? _secure.delete(key: 'desktop')
      : _secure.write(key: 'desktop', value: jsonEncode(value.toJson()));

  Future<File> _cache() async =>
      File('${(await getApplicationSupportDirectory()).path}/snapshot.json');
  Future<Map<String, dynamic>?> loadSnapshot() async {
    final file = await _cache();
    if (!await file.exists()) return null;
    return jsonDecode(await file.readAsString()) as Map<String, dynamic>;
  }

  Future<void> saveSnapshot(Map<String, dynamic>? snapshot) async {
    final file = await _cache();
    if (snapshot == null) {
      if (await file.exists()) await file.delete();
      return;
    }
    await file.parent.create(recursive: true);
    final pending = File('${file.path}.tmp');
    await pending.writeAsString(jsonEncode(snapshot), flush: true);
    await pending.rename(file.path);
  }
}
