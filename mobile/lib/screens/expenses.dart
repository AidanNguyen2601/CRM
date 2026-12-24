import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

const expenseCategories = {
  'Entertainment': 'Tiếp khách',
  'Travel': 'Đi lại',
  'Lodging': 'Lưu trú',
  'Gift': 'Quà tặng',
  'Event': 'Hội nghị / sự kiện',
  'Marketing': 'Tài liệu / quảng cáo',
  'Other': 'Khác',
};
const expenseStatuses = {'Draft': 'Nháp', 'Submitted': 'Chờ duyệt', 'Approved': 'Đã duyệt', 'Rejected': 'Từ chối', 'Paid': 'Đã thanh toán'};
const expenseColors = {'Draft': ink, 'Submitted': amber, 'Approved': sky, 'Rejected': red, 'Paid': green};

/// Chi phí bán hàng của tôi
class ExpensesScreen extends StatefulWidget {
  const ExpensesScreen({super.key});

  @override
  State<ExpensesScreen> createState() => _ExpensesScreenState();
}

class _ExpensesScreenState extends State<ExpensesScreen> {
  int version = 0;

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Chi phí của tôi')),
      floatingActionButton: api.can('Expenses.Create')
          ? FloatingActionButton.extended(
              icon: const Icon(Icons.add),
              label: const Text('Khai chi phí'),
              onPressed: () async {
                final ok = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => const ExpenseForm()));
                if (ok == true && mounted) setState(() => version++);
              },
            )
          : null,
      body: Loader<List<Map<String, dynamic>>>(
        key: ValueKey(version),
        load: () => api.list('mobile/v1/expenses'),
        builder: (context, rows, reload) => [
          if (rows.isEmpty) const Empty('Chưa có phiếu chi phí nào.', icon: Icons.receipt_long),
          for (final e in rows)
            ListTile(
              leading: Icon(Icons.receipt_long, color: expenseColors[e['status']] ?? ink),
              title: Text('${money(e['amount'])} · ${expenseCategories[e['category']] ?? e['category']}'),
              subtitle: Text([
                '${e['number']} · ${date(e['date'])}${e['customer'] != null ? ' · ${e['customer']}' : ''}',
                e['description'] as String,
                if (e['status'] == 'Rejected' && e['rejectReason'] != null) 'Lý do từ chối: ${e['rejectReason']}',
              ].join('\n')),
              isThreeLine: true,
              trailing: Text(expenseStatuses[e['status']] ?? '${e['status']}', style: TextStyle(color: expenseColors[e['status']] ?? ink, fontWeight: FontWeight.w600)),
            ),
        ],
      ),
    );
  }
}

class ExpenseForm extends StatefulWidget {
  const ExpenseForm({super.key});

  @override
  State<ExpenseForm> createState() => _ExpenseFormState();
}

class _ExpenseFormState extends State<ExpenseForm> {
  final amount = TextEditingController();
  final description = TextEditingController();
  Map<String, dynamic>? customer;
  String category = 'Entertainment';
  DateTime day = DateTime.now();
  XFile? receipt;
  bool busy = false;

  Future<void> pick(ImageSource source) async {
    try {
      final f = await ImagePicker().pickImage(source: source, maxWidth: 1600, maxHeight: 1600, imageQuality: 70);
      if (f != null) setState(() => receipt = f);
    } catch (_) {
      if (mounted) toast(context, 'Không mở được máy ảnh / thư viện ảnh.');
    }
  }

  Future<void> save(bool submit) async {
    final value = int.tryParse(amount.text.replaceAll(RegExp(r'[^0-9]'), ''));
    if (value == null || value < 1000 || description.text.trim().isEmpty) {
      toast(context, 'Nhập số tiền (từ 1.000 đ) và nội dung chi.');
      return;
    }
    setState(() => busy = true);
    Map<String, dynamic>? image;
    if (receipt != null) image = {'fileName': receipt!.name, 'base64': base64Encode(await receipt!.readAsBytes())};
    String? warning;
    if (!mounted) return;
    final ok = await run(context, () async {
      final r = await api.post('mobile/v1/expenses', {
        'category': category,
        'amount': value,
        'date': '${day.year}-${day.month.toString().padLeft(2, '0')}-${day.day.toString().padLeft(2, '0')}',
        'description': description.text.trim(),
        'customerId': customer?['id'],
        'submit': submit,
        'receipt': image,
      });
      warning = r['error'] as String?;
    });
    if (!mounted) return;
    setState(() => busy = false);
    if (ok) {
      toast(context, warning ?? (submit ? 'Đã gửi duyệt phiếu chi phí.' : 'Đã lưu nháp phiếu chi phí.'));
      Navigator.pop(context, true);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Khai chi phí')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Wrap(spacing: 8, runSpacing: 4, children: [
            for (final c in expenseCategories.entries) ChoiceChip(label: Text(c.value), selected: category == c.key, onSelected: (_) => setState(() => category = c.key)),
          ]),
          const SizedBox(height: 12),
          TextField(controller: amount, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số tiền (đ) *', border: OutlineInputBorder())),
          const SizedBox(height: 12),
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.event),
            title: Text('Ngày chi: ${date(day.toIso8601String())}'),
            trailing: const Icon(Icons.edit_calendar),
            onTap: () async {
              final d = await showDatePicker(context: context, initialDate: day, firstDate: DateTime.now().subtract(const Duration(days: 365)), lastDate: DateTime.now());
              if (d != null) setState(() => day = d);
            },
          ),
          TextField(controller: description, maxLength: 500, minLines: 2, maxLines: 4, decoration: const InputDecoration(labelText: 'Nội dung chi *', border: OutlineInputBorder())),
          Autocomplete<Map<String, dynamic>>(
            displayStringForOption: (c) => c['name'] as String,
            optionsBuilder: (value) async {
              if (value.text.trim().length < 2) return const [];
              try {
                return await api.list('mobile/v1/expense-customers', {'q': value.text.trim()});
              } on ApiException {
                return const [];
              }
            },
            onSelected: (c) => customer = c,
            fieldViewBuilder: (context, controller, focus, submit) => TextField(
              controller: controller,
              focusNode: focus,
              onChanged: (_) => customer = null,
              decoration: const InputDecoration(labelText: 'Khách hàng liên quan (gõ để tìm)', border: OutlineInputBorder()),
            ),
          ),
          const SizedBox(height: 12),
          Row(children: [
            Expanded(child: OutlinedButton.icon(onPressed: () => pick(ImageSource.camera), icon: const Icon(Icons.photo_camera), label: const Text('Chụp hoá đơn'))),
            const SizedBox(width: 8),
            Expanded(child: OutlinedButton.icon(onPressed: () => pick(ImageSource.gallery), icon: const Icon(Icons.photo_library), label: const Text('Chọn ảnh'))),
          ]),
          if (receipt != null)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: const Icon(Icons.image, color: green),
              title: Text(receipt!.name, overflow: TextOverflow.ellipsis),
              trailing: IconButton(icon: const Icon(Icons.close), onPressed: () => setState(() => receipt = null)),
            ),
          const SizedBox(height: 16),
          Row(children: [
            Expanded(child: OutlinedButton(onPressed: busy ? null : () => save(false), child: const Text('Lưu nháp'))),
            const SizedBox(width: 8),
            Expanded(child: FilledButton(onPressed: busy ? null : () => save(true), child: const Text('Gửi duyệt'))),
          ]),
        ]),
      );
}
