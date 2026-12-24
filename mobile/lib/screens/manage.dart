import 'package:flutter/material.dart';

import '../api.dart';
import '../theme.dart';
import '../ui.dart';

/// Thanh tiến độ cho từng chỉ tiêu KPI.
class KpiBars extends StatelessWidget {
  const KpiBars(this.metrics, {super.key});
  final List metrics;

  @override
  Widget build(BuildContext context) => Column(children: [
        for (final m in metrics.cast<Map<String, dynamic>>())
          Padding(
            padding: const EdgeInsets.symmetric(vertical: 6),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Row(children: [
                Expanded(child: Text(m['label'] as String, style: const TextStyle(color: ink))),
                Text(
                  (m['target'] as num) == 0
                      ? '${m['money'] == true ? shortMoney(m['actual']) : m['actual']} · chưa giao'
                      : '${m['money'] == true ? shortMoney(m['actual']) : m['actual']} / ${m['money'] == true ? shortMoney(m['target']) : m['target']}',
                  style: const TextStyle(fontWeight: FontWeight.w600, color: muted, fontSize: 13),
                ),
              ]),
              const SizedBox(height: 6),
              ClipRRect(
                borderRadius: BorderRadius.circular(8),
                child: LinearProgressIndicator(
                  value: ((m['percent'] as num) / 100).clamp(0, 1).toDouble(),
                  minHeight: 8,
                  backgroundColor: line,
                  color: (m['percent'] as num) >= 100 ? green : brand,
                ),
              ),
            ]),
          ),
      ]);
}

class TeamKpiScreen extends StatelessWidget {
  const TeamKpiScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('KPI tháng này')),
        body: Loader<Map<String, dynamic>>(
          load: () => api.get('mobile/v1/kpi'),
          builder: (context, d, reload) => [
            const Section('Cả đội'),
            Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: KpiBars(d['total'] as List)),
            const Section('Theo nhân viên'),
            for (final m in (d['members'] as List).cast<Map<String, dynamic>>())
              ExpansionTile(
                title: Text(m['fullName'] as String),
                childrenPadding: const EdgeInsets.fromLTRB(16, 0, 16, 12),
                children: [KpiBars(m['metrics'] as List)],
              ),
          ],
        ),
      );
}

class ReceivablesScreen extends StatelessWidget {
  const ReceivablesScreen({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Công nợ phải thu')),
        body: Loader<Map<String, dynamic>>(
          load: () => api.get('mobile/v1/receivables'),
          builder: (context, d, reload) {
            final items = (d['items'] as List).cast<Map<String, dynamic>>();
            final today = DateUtils.dateOnly(DateTime.now());
            return [
              AppCard(
                child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  const Text('Tổng còn phải thu', style: TextStyle(color: muted)),
                  Text(money(d['total']), style: const TextStyle(fontSize: 28, fontWeight: FontWeight.w800, color: ink)),
                  const SizedBox(height: 4),
                  Pill('Quá hạn ${money(d['overdue'])}', red),
                ]),
              ),
              if (items.isEmpty) const Empty('Không có hoá đơn còn nợ.'),
              for (final i in items)
                RowCard(
                  leading: IconBadge(Icons.receipt_long, (DateTime.tryParse(i['dueDate'] as String? ?? '')?.isBefore(today) ?? false) ? red : amber),
                  title: i['customer'] as String? ?? '',
                  subtitle: 'HĐ ${i['number'] ?? ''} · hạn ${date(i['dueDate'])}',
                  trailing: Text(money(i['outstanding']), style: const TextStyle(fontWeight: FontWeight.w700)),
                ),
            ];
          },
        ),
      );
}

/// Duyệt: đề nghị nhiều cấp (ký hợp đồng, vượt hạn mức, hoàn tiền) và chiết khấu báo giá.
class ApprovalsScreen extends StatelessWidget {
  const ApprovalsScreen({super.key});

  Future<void> decide(BuildContext context, String path, bool approve, VoidCallback reload) async {
    final note = await askText(context, approve ? 'Ý kiến khi duyệt (không bắt buộc)' : 'Lý do từ chối', required: !approve);
    if (note == null || !context.mounted) return;
    if (await run(context, () => api.post(path, {'approve': approve, 'note': note}), approve ? 'Đã duyệt.' : 'Đã từ chối.')) reload();
  }

  Widget buttons(BuildContext context, String path, VoidCallback reload) => Row(mainAxisAlignment: MainAxisAlignment.end, children: [
        TextButton(onPressed: () => decide(context, path, false, reload), child: const Text('Từ chối')),
        const SizedBox(width: 8),
        FilledButton(onPressed: () => decide(context, path, true, reload), child: const Text('Duyệt')),
      ]);

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Duyệt')),
        body: Loader<(List<Map<String, dynamic>>, List<Map<String, dynamic>>)>(
          load: () async {
            final requests = api.can('Approvals.View') ? await api.list('mobile/v1/approvals/requests') : <Map<String, dynamic>>[];
            final quotes = api.isManager && api.can('Quotes.View') ? await api.list('mobile/v1/approvals') : <Map<String, dynamic>>[];
            return (requests, quotes);
          },
          builder: (context, data, reload) => [
            if (data.$1.isEmpty && data.$2.isEmpty) const Empty('Không có việc chờ bạn duyệt.'),
            if (data.$1.isNotEmpty) const Section('Đề nghị duyệt'),
            for (final r in data.$1)
              Card(
                margin: const EdgeInsets.fromLTRB(12, 8, 12, 0),
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Row(children: [
                      Expanded(child: Text('${r['kindLabel']}', style: const TextStyle(color: muted, fontSize: 12))),
                      Text('Cấp ${r['level']}/${r['levels']}', style: const TextStyle(color: sky, fontWeight: FontWeight.w600, fontSize: 12)),
                    ]),
                    const SizedBox(height: 2),
                    Text('${r['title']}', style: Theme.of(context).textTheme.titleMedium),
                    Text('${money(r['amount'])} · ${r['requester'] ?? ''} · ${date(r['requestedAt'], time: true)}'),
                    if ((r['reason'] as String?)?.isNotEmpty == true)
                      Padding(padding: const EdgeInsets.only(top: 6), child: Text('Lý do: ${r['reason']}', style: const TextStyle(color: ink))),
                    for (final s in (r['steps'] as List).cast<Map<String, dynamic>>().where((s) => s['status'] == 'Approved'))
                      Text('✓ Cấp ${s['level']}${s['label'] != null ? ' (${s['label']})' : ''} đã duyệt${(s['comment'] as String?)?.isNotEmpty == true ? ': ${s['comment']}' : ''}',
                          style: const TextStyle(color: green, fontSize: 12)),
                    if (api.can('Approvals.Edit')) buttons(context, 'mobile/v1/approvals/requests/${r['id']}', reload),
                  ]),
                ),
              ),
            if (data.$2.isNotEmpty) const Section('Chiết khấu báo giá'),
            for (final q in data.$2)
              Card(
                margin: const EdgeInsets.fromLTRB(12, 8, 12, 0),
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                    Text('${q['number']} · ${q['customer'] ?? ''}', style: Theme.of(context).textTheme.titleMedium),
                    Text('${q['owner'] ?? ''} · ${date(q['quoteDate'])}'),
                    Text('Chiết khấu ${q['discount']}% · tổng ${money(q['total'])}'),
                    if (api.can('Quotes.Edit')) buttons(context, 'mobile/v1/approvals/quotes/${q['id']}', reload),
                  ]),
                ),
              ),
          ],
        ),
      );
}

/// Việc gấp: khiếu nại quá hạn / sắp hạn, thiết bị đến hạn bảo trì (ghi nhận tại chỗ), phiếu chi hoàn tiền chờ chi.
class UrgentScreen extends StatelessWidget {
  const UrgentScreen({super.key});

  Future<void> recordVisit(BuildContext context, Map<String, dynamic> a, VoidCallback reload) async {
    final note = await askText(context, 'Đã bảo trì ${a['name']} – nội dung / kết quả');
    if (note == null || !context.mounted) return;
    if (await run(context, () => api.post('mobile/v1/assets/${a['id']}/visits', {'kind': 'Maintenance', 'notes': note}), 'Đã ghi nhận bảo trì.')) reload();
  }

  Future<void> logContact(BuildContext context, Map<String, dynamic> c, VoidCallback reload) async {
    final note = await askText(context, 'Đã liên hệ ${c['name']} – nội dung trao đổi');
    if (note == null || !context.mounted) return;
    if (await run(context, () => api.post('mobile/v1/care/${c['customerId']}/contact', {'type': 'Call', 'note': note}), 'Đã ghi nhận liên hệ.')) reload();
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Việc gấp')),
        body: Loader<Map<String, dynamic>>(
          load: () => api.get('mobile/v1/urgent'),
          builder: (context, d, reload) {
            final complaints = (d['complaints'] as List).cast<Map<String, dynamic>>();
            final maintenance = (d['maintenance'] as List).cast<Map<String, dynamic>>();
            final refunds = (d['refunds'] as List).cast<Map<String, dynamic>>();
            final care = ((d['care'] as List?) ?? const []).cast<Map<String, dynamic>>();
            return [
              if (complaints.isEmpty && maintenance.isEmpty && refunds.isEmpty && care.isEmpty) const Empty('Không có việc gấp.', icon: Icons.check_circle_outline),
              if (complaints.isNotEmpty) const Section('Khiếu nại cần xử lý'),
              for (final c in complaints)
                ListTile(
                  leading: Icon(Icons.report_problem, color: c['overdue'] == true ? red : amber),
                  title: Text('${c['number']} · ${c['subject']}'),
                  subtitle: Text('${c['customer'] ?? ''} · hạn ${date(c['dueDate'])}${c['overdue'] == true ? ' (quá hạn)' : ''}${c['severity'] == 'High' ? ' · nghiêm trọng' : ''}'),
                ),
              if (maintenance.isNotEmpty) const Section('Bảo trì đến hạn'),
              for (final a in maintenance)
                ListTile(
                  leading: Icon(Icons.build_circle, color: a['overdue'] == true ? red : sky),
                  title: Text('${a['name']}${a['serialNumber'] != null ? ' · ${a['serialNumber']}' : ''}'),
                  subtitle: Text('${a['customer'] ?? ''}${a['location'] != null ? ' · ${a['location']}' : ''} · ${date(a['nextDate'])}'),
                  trailing: api.can('Assets.Edit') ? TextButton(onPressed: () => recordVisit(context, a, reload), child: const Text('Đã bảo trì')) : null,
                ),
              if (refunds.isNotEmpty) const Section('Hoàn tiền chờ chi'),
              for (final r in refunds)
                ListTile(
                  leading: const Icon(Icons.payments, color: green),
                  title: Text('${r['number']} · ${money(r['amount'])}'),
                  subtitle: Text('${r['customer'] ?? ''} · ghi đã chi trên web sau khi chuyển khoản'),
                ),
              if (care.isNotEmpty) const Section('Khách quá hạn chăm sóc'),
              for (final c in care)
                ListTile(
                  leading: const Icon(Icons.support_agent, color: red),
                  title: Text('${c['name']}'),
                  subtitle: Text('Quá hạn ${c['daysOverdue']} ngày · liên hệ gần nhất ${c['lastContact'] != null ? date(c['lastContact']) : 'chưa có'} · chu kỳ ${c['interval']} ngày'),
                  trailing: TextButton(onPressed: () => logContact(context, c, reload), child: const Text('Đã liên hệ')),
                ),
            ];
          },
        ),
      );
}
