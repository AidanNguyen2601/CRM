import 'package:crm_mobile/screens/login.dart';
import 'package:crm_mobile/ui.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  testWidgets('Đăng nhập thiếu thông tin thì báo lỗi', (tester) async {
    await tester.pumpWidget(const MaterialApp(home: LoginScreen()));
    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pump();
    expect(find.text('Nhập tên đăng nhập và mật khẩu.'), findsOneWidget);
  });

  test('Rút gọn số tiền', () {
    expect(shortMoney(2500000000), '2,5 tỷ');
    expect(shortMoney(3000000), '3 tr');
    expect(shortMoney(null), '0');
  });
  test('Thông tin khách cá nhân', () {
    expect(personLine({'gender': 'Female'}), 'Nữ');
    final b = DateTime.now().subtract(const Duration(days: 365 * 30 + 20));
    expect(personLine({'birthDate': b.toIso8601String()}), startsWith('30 tuổi'));
    expect(personLine({}), '');
  });
  testWidgets('CCCD bị che có nút Hiện, không che thì không có', (tester) async {
    await tester.pumpWidget(const MaterialApp(home: Scaffold(body: Column(children: [
      ContactLine(value: '••••••555', type: 'Customer', id: 1, kind: ContactKind.idCard),
      ContactLine(value: '079192000555', type: 'Customer', id: 1, kind: ContactKind.idCard),
    ]))));
    expect(find.text('CCCD: ••••••555'), findsOneWidget);
    expect(find.text('CCCD: 079192000555'), findsOneWidget);
    expect(find.text('Hiện'), findsOneWidget);
  });
}
