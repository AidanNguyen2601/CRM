import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:http/http.dart' as http;

class ApiException implements Exception {
  ApiException(this.message, {this.code, this.status = 0});
  final String message;
  final String? code;
  final int status;
  @override
  String toString() => message;
}

/// Kết nối CRM: giữ địa chỉ máy chủ, phiên đăng nhập và quyền của người dùng.
class Api extends ChangeNotifier {
  /// Máy ảo Android gọi máy tính chủ qua 10.0.2.2. Đổi khi build: --dart-define=CRM_URL=https://...
  static const defaultServer = String.fromEnvironment('CRM_URL', defaultValue: 'http://10.0.2.2:8100');

  final _store = const FlutterSecureStorage();
  String server = defaultServer;
  String? _token;
  Map<String, dynamic>? me;

  bool get signedIn => me != null;
  bool get isManager => me?['isManager'] == true;
  bool can(String permission) => (me?['permissions'] as List?)?.contains(permission) ?? false;

  Future<void> restore() async {
    server = await _store.read(key: 'server') ?? defaultServer;
    _token = await _store.read(key: 'token');
    if (_token == null) return;
    try {
      me = await get('mobile/v1/me');
    } on ApiException {
      // Hết phiên hoặc chưa có mạng: quay về màn hình đăng nhập
    }
  }

  Future<void> login(String serverUrl, String username, String password, String? code) async {
    server = serverUrl.trim().replaceAll(RegExp(r'/+$'), '');
    _token = null;
    final r = await post('mobile/v1/auth/login', {'username': username, 'password': password, 'code': code});
    _token = r['token'] as String;
    me = await get('mobile/v1/me');
    await _store.write(key: 'server', value: server);
    await _store.write(key: 'token', value: _token);
    notifyListeners();
  }

  Future<void> logout() async {
    _token = null;
    me = null;
    await _store.delete(key: 'token');
    notifyListeners();
  }

  Future<Map<String, dynamic>> get(String path, [Map<String, String>? query]) => _send('GET', path, query: query);
  Future<Map<String, dynamic>> post(String path, [Object? body, Map<String, String>? query]) => _send('POST', path, body: body, query: query);
  Future<Map<String, dynamic>> patch(String path, Object body) => _send('PATCH', path, body: body);

  /// Danh sách { data: [...] }
  Future<List<Map<String, dynamic>>> list(String path, [Map<String, String>? query]) async =>
      ((await get(path, query))['data'] as List).cast<Map<String, dynamic>>();

  Future<Map<String, dynamic>> _send(String method, String path, {Object? body, Map<String, String>? query}) async {
    var uri = Uri.parse('$server/api/$path');
    if (query != null && query.isNotEmpty) uri = uri.replace(queryParameters: query);
    final request = http.Request(method, uri)..followRedirects = false;
    request.headers['Accept'] = 'application/json';
    if (_token != null) request.headers['Authorization'] = 'Bearer $_token';
    if (body != null || method != 'GET') {
      request.headers['Content-Type'] = 'application/json; charset=utf-8';
      request.body = jsonEncode(body ?? {});
    }

    http.Response response;
    try {
      response = await http.Response.fromStream(await request.send()).timeout(const Duration(seconds: 20));
    } on TimeoutException {
      throw ApiException('Máy chủ không phản hồi. Kiểm tra mạng rồi thử lại.');
    } catch (_) {
      throw ApiException('Không kết nối được máy chủ $server.');
    }

    Object? data;
    try {
      data = response.body.isEmpty ? null : jsonDecode(utf8.decode(response.bodyBytes));
    } on FormatException {
      data = null;
    }
    if (response.statusCode >= 200 && response.statusCode < 300) {
      return data is Map<String, dynamic> ? data : <String, dynamic>{};
    }

    final map = data is Map<String, dynamic> ? data : const <String, dynamic>{};
    if (response.statusCode == 401 && _token != null) {
      await logout();
      throw ApiException('Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.', status: 401);
    }
    // Lỗi kiểm tra dữ liệu của ASP.NET nằm trong "errors"
    final errors = map['errors'];
    final message = map['message'] as String? ??
        (errors is Map ? errors.values.expand((v) => v as List).join('\n') : null) ??
        (response.statusCode == 429 ? 'Thao tác quá nhanh, thử lại sau một phút.' : 'Lỗi máy chủ (${response.statusCode}).');
    throw ApiException(message, code: map['error'] as String?, status: response.statusCode);
  }
}

final api = Api();
