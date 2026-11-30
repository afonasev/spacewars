#!/usr/bin/env python3
"""Explicit native QA routes. Default UI; full is explicit; see .agents/references/qa-scope.md."""
import argparse
from collections import Counter
from datetime import datetime, timezone
import hashlib
import json
import math
import os
from pathlib import Path
import re
import subprocess
import tempfile
import time
import xml.etree.ElementTree as ET
from qa_project_settings import ProjectSettingsGuard
from release_qa_cases import AREAS, release_contract

ROOT = Path(__file__).resolve().parents[1]
# Expected case multiplicities are a gate contract, not inferred from a possibly
# broken discovery result. Update only after reviewing a deliberate test change.
UI_METHODS = {
    'ExistingActionsAreGroupedAndFocusable': 1,
    'ModalReflectsExistingSnapshotState': 3,
    'TerminalFocusCyclesOnlyBetweenRestartAndExit': 2,
    'TerminalKeyEventsStayInModalAndSubmitRestart': 2,
    'TerminalExitButtonRequestsNormalPlayerExit': 1,
    'EscapeFromPauseResumesAndReturnsFieldFocus': 1,
    'ResumeClosesModalAndReturnsFocusToField': 1,
    'ResponsiveLayoutKeepsTheSameActionsAndFocus': 2,
    'HudFocusCanBeEnteredAndLeftWithoutChangingGameActions': 1,
    'NarrowViewportKeepsVisibleActionBoundsInsidePanel': 1,
    'PopulatedResearchStaysBesideMapWithoutCoveringHeaderAt800': 1,
    'RestartedSnapshotReleasesTerminalScopeBeforeWorldEscape': 1,
    'TerminalResultsFitAndKeepFocusAtCheckedViewports': 1,
}
# Only reviewed presentation fixtures may join the UI gate. Keep multiplicities
# explicit so an accidentally narrowed discovery cannot make this route green.
UI_AFFECTED_METHODS = {
    'PlayableBattleHudTests': {
        'ArmyPopoverUsesWholeOwnLivingArmyAndFocus': 1,
        'RingKeepsRepeatWhenPurchaseUnavailableAndBlocksStaleAction': 1,
        'CircularActionsStayInsideCompactViewport': 1,
        'PaintedSectorsHaveExclusivePointerTargets': 1,
        'PrecisionPanelsRenderPopulatedQueuesAtBothViewports': 1,
        'ApprovedIconsKeepSemanticMappingsAndQueueStates': 1,
        'ApprovedIconsRenderAtHudSizes': 1,
        'StartingCameraAndZoomKeepUnitsClose': 1,
    },
    'PlayableProductionHudTests': {
        'ShkvalQueueShowsActualKindAndPause': 1,
        'ExplorerQueueShowsKindProgressAndPausedControl': 1,
        'SixControlsKeepIdentityWhileOrdersShiftAndPauseDisablesActions': 1,
    },
    'PlayableScienceHudTests': {
        'BlockedActionRemainsFocusableAndExplainsRequirementWithoutCommand': 1,
        'ProgressIsCancellableButPauseSaleAndEnemyAreNotInteractive': 1,
        'CompletedRefinerySwapsOnlyModelAndUsesAuthoredTurbineAxis': 1,
        'ScienceCenterShowsSixResearchSlotsWithActiveAndWaitingOrders': 1,
    },
    'PlayableBuildingLifecycleHudTests': {
        'ConfirmationResetsOnSelectionAvailabilityFocusAndPause': 1,
        'WaitingRepairRemainsCancellableAndSaleShowsConsequences': 1,
    },
}


# This filter retains the installed-menu regression, which checks that the
# ordinary menu skips the campaign. The two unnamed cases use Campaign terrain.
CAMPAIGN_EXCLUSION = (
    r'(?i)^(?!.*InstalledMenuSkipsCampaignAndOpensNetworkCatalog).*(?:Campaign|DisputedTerritory)',
    r'PreparedMapSceneTests\.(?:CorruptVariantRegeneratesAndCancelledRestoreReleasesResources|'
    r'ChangedProfileRebuildsThenPersistsAndWorldsOwnTheirFogMeshesAndGate)(?:\b|$)',
)



def is_explicit_not_run(case):
    return (case.get('runstate') == 'Explicit' and case.get('result') == 'Skipped'
            and case.get('label') == 'Explicit')


def validate_results(path, fixtures=(), ui=False, release_noncampaign=False):
    return validate_nunit_run(ET.parse(path).getroot(), fixtures, ui, release_noncampaign)


def validate_nunit_run(root, fixtures=(), ui=False, release_noncampaign=False):
    cases = root.findall('.//test-case')
    if root.tag != 'test-run' or root.get('result') != 'Passed' or not cases:
        raise ValueError('Requires a nonempty Passed NUnit test-run')
    names = [case.get('fullname', '') for case in cases]
    if len(set(names)) != len(names) or any(not name for name in names):
        raise ValueError('Missing or duplicate test identity')
    explicit_not_run = {case.get('fullname') for case in cases
                        if release_noncampaign and is_explicit_not_run(case)}
    if release_noncampaign:
        if any(re.search(pattern, name) for name in names for pattern in CAMPAIGN_EXCLUSION):
            raise ValueError('Campaign test discovered in release qualification')
        if any(case.get('runstate') == 'Explicit' and not is_explicit_not_run(case) for case in cases):
            raise ValueError('Explicit tests must remain NotRun during release qualification')
    if any(case.get('result') != 'Passed' and case.get('fullname') not in explicit_not_run for case in cases):
        raise ValueError('Failed, inconclusive or non-explicit skipped cases cannot pass a gate')
    passed = len(cases) - len(explicit_not_run)
    if not passed:
        raise ValueError('Requires executed tests')
    for key, expected in (('failed', 0), ('skipped', len(explicit_not_run)), ('inconclusive', 0),
                          ('total', len(cases)), ('passed', passed)):
        if int(root.get(key, '0')) != expected:
            raise ValueError('Unexpected NUnit ' + key + ' count')
    executed_names = [name for name in names if name not in explicit_not_run]
    methods = [name.split('(', 1)[0] for name in executed_names]

    def selected(method, fixture):
        # NUnit accepts either a complete fixture or an exact method filter. Keep
        # parameterized cases together, while rejecting unrelated sibling methods.
        return method == fixture or method.rsplit('.', 1)[0] == fixture

    for fixture in fixtures:
        if not any(selected(method, fixture) for method in methods):
            raise ValueError('Missing fixture: ' + fixture)
    if fixtures and any(not any(selected(method, fixture) for fixture in fixtures) for method in methods):
        raise ValueError('Unexpected fixture in focused result')
    if ui:
        contracts = {'PlayableUiShellTests': UI_METHODS, **UI_AFFECTED_METHODS}
        selected = fixtures or ('PlayableUiShellTests',)
        if 'PlayableUiShellTests' not in selected or any(f not in contracts for f in selected):
            raise ValueError('UI requires shell and approved affected HUD fixtures')
        expected = Counter({fixture + '.' + method: count
                            for fixture in selected for method, count in contracts[fixture].items()})
        if Counter(methods) != expected:
            raise ValueError('Incomplete or changed UI test contract')
    result = {'passed': passed, 'test_duration_seconds': float(root.get('duration', '0')), 'tests': executed_names}
    if release_noncampaign:
        result['explicit_not_run'] = sorted(explicit_not_run)
    return result


def record_timings(check, root):
    duration = None
    if root is not None and root.tag == 'test-run':
        try:
            reported = float(root.get('duration', 'nan'))
            if math.isfinite(reported) and reported >= 0:
                duration = reported
        except ValueError:
            pass
    admission = check.get('host_admission_seconds')
    editor_wall = None if admission is None else check['wall_seconds'] - admission
    # Includes startup, import and shutdown. Partial results still fail validation.
    overhead = None
    if editor_wall is not None and duration is not None and duration <= editor_wall:
        overhead = editor_wall - duration
    check.update(test_duration_seconds=duration, editor_wall_seconds=editor_wall,
                 non_test_wall_seconds=overhead)


def plan(scope, platform=None, fixtures=(), affected=()):
    if affected and scope != 'ui':
        raise ValueError('--affected-fixture is only allowed with --scope ui')
    if scope == 'ui':
        if len(set(affected)) != len(affected) or any(f not in UI_AFFECTED_METHODS for f in affected):
            raise ValueError('Select distinct exact approved affected HUD fixtures')
        return [('PlayMode', ('PlayableUiShellTests', *affected))]
    if scope == 'focused':
        if platform not in ('EditMode', 'PlayMode') or not fixtures:
            raise ValueError('Focused requires --platform and at least one --fixture (fully qualified class)')
        if any(not re.fullmatch(r'[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*', f) for f in fixtures):
            raise ValueError('Use exact fixture names, not regex or method filters')
        if len(set(fixtures)) != len(fixtures):
            raise ValueError('Duplicate fixture')
        return [(platform, tuple(fixtures))]
    if scope == 'full':
        return [('EditMode', ()), ('PlayMode', ())]
    raise ValueError('Unknown scope')


def provenance():
    def git(*args):
        return subprocess.check_output(['git', '-C', str(ROOT), *args], text=True).strip()
    sources = {}
    for name in ('unity/Assets/Spacewars/Content/Resources/PlayableProfile.json',
                 'unity/Assets/Spacewars/Content/Resources/ThreeCrossingsProfile.json',
                 'unity/Assets/Spacewars/Content/Resources/ThreeCrossingsSurfaceProfile.json'):
        path = ROOT / name
        if path.is_file():
            data = json.loads(path.read_text())
            sources[name] = {'sha256': hashlib.sha256(path.read_bytes()).hexdigest(),
                             'identity': {k: data[k] for k in ('releaseRef', 'id', 'profileId', 'revision',
                                          'sourceProfileId', 'sourceProfileRevision') if k in data}}
    return {'revision': git('rev-parse', 'HEAD'), 'dirty': git('status', '--short'),
            'diff_sha256': hashlib.sha256(subprocess.check_output(['git', '-C', str(ROOT), 'diff', 'HEAD'])).hexdigest(),
            'sources': sources}


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--scope', choices=('ui', 'focused', 'release', 'full'), default='ui')
    parser.add_argument('--release-area', choices=sorted(AREAS), action='append', default=[],
                        help='Add an affected area to the ordinary release checks (repeatable)')
    parser.add_argument('--platform', choices=('EditMode', 'PlayMode'))
    parser.add_argument('--fixture', action='append', default=[])
    parser.add_argument('--affected-fixture', action='append', default=[],
                        help='UI only: complete battle, production, science or building lifecycle HUD fixture (repeatable)')
    parser.add_argument('--exclusive', action='store_true',
                        help='Exclusive unity-run admission for performance measurements or UI/focus QA')
    parser.add_argument('--confirm-full-run', action='store_true',
                        help='Record prior explicit human approval for full tests, including production')
    parser.add_argument('--release-noncampaign', action='store_true',
                        help='Full only: exclude the campaign; record NUnit Explicit cases as NotRun')
    parser.add_argument('--plan', action='store_true')
    args = parser.parse_args()
    try:
        if args.scope != 'focused' and (args.platform or args.fixture):
            raise ValueError('Filters are only allowed with --scope focused')
        if args.release_noncampaign and args.scope != 'full':
            raise ValueError('--release-noncampaign requires --scope full')
        if args.scope == 'release':
            if args.affected_fixture:
                raise ValueError('--affected-fixture is only allowed with --scope ui')
            contract = release_contract(args.release_area, UI_METHODS)
            selection = [(platform, tuple(cases)) for platform, cases in contract.items()]
        else:
            if args.release_area:
                raise ValueError('--release-area requires --scope release')
            selection = plan(args.scope, args.platform, args.fixture, args.affected_fixture)
            contract = None
    except ValueError as error:
        parser.error(str(error))
    record = {'scope': args.scope, 'suites': selection, 'policy': '.agents/references/qa-scope.md',
              'full_gameplay_gate': args.scope == 'full', 'result': 'NotRun',
              'host_mode': 'exclusive' if args.exclusive else 'shared'}
    environment = None
    if args.release_noncampaign:
        record['release_noncampaign'] = {'exclude': CAMPAIGN_EXCLUSION, 'explicit': 'NotRun'}
        environment = {**os.environ, 'SPACEWARS_QA_EXCLUDE_CAMPAIGN': '1'}
    if contract is not None:
        record['release_areas'] = args.release_area
        record['expected_methods'] = contract
    if args.plan:
        print(json.dumps(record, indent=2)); return 0
    if args.scope == 'full' and not args.confirm_full_run:
        parser.error('Full tests require prior explicit human approval and --confirm-full-run')
    record['full_run_confirmed'] = args.confirm_full_run
    destination = ROOT / '.local/qa'
    destination.mkdir(parents=True, exist_ok=True)
    evidence = Path(tempfile.mkdtemp(prefix=args.scope + '-', dir=destination))
    record.update(provenance())
    if (args.release_noncampaign or contract is not None) and record['dirty']:
        parser.error('Release qualification requires clean committed source')
    if contract is not None:
        environment = {**os.environ,
                       'SPACEWARS_QA_EXCLUDE_CAMPAIGN': '1',
                       'RELAY_MAPS_PREPARED': '1',
                       'ANTENNA_CITY_EVIDENCE': str(evidence / 'city'),
                       'RELAY_MAPS_EVIDENCE': str(evidence / 'relay'),
                       'RELAY_PAVING_EVIDENCE': str(evidence / 'relay')}
        environment.pop('RELAY_MAPS_CASES', None)
    record.update(started_utc=datetime.now(timezone.utc).isoformat(), checks=[], result='Failed')
    (evidence / 'plan.json').write_text(json.dumps(record, indent=2) + '\n')
    # Capture untracked runner bytes too; HEAD alone cannot identify a dirty run.
    (evidence / 'runner.py').write_bytes(Path(__file__).read_bytes())
    (evidence / 'tracked.diff').write_bytes(subprocess.check_output(['git', '-C', str(ROOT), 'diff', 'HEAD']))
    started = time.monotonic()
    settings = ProjectSettingsGuard(ROOT, evidence / 'project-settings')
    try:
        for platform, fixtures in selection:
            stem = platform.lower()
            xml = evidence / (stem + '.xml')
            log = evidence / (stem + '.log')
            command = [str(ROOT / 'tools/unity.sh'), record['host_mode'], '-batchmode', '-noaudio', '-muted', '-runTests',
                       '-testPlatform', platform, '-testResults', str(xml), '-logFile', str(log)]
            if platform == 'EditMode': command.append('-nographics')
            if fixtures: command.extend(['-testFilter', ';'.join(fixtures)])
            if args.release_noncampaign:
                command.extend(['-testFilter', ';'.join('!' + pattern for pattern in CAMPAIGN_EXCLUSION)])
            check = {'command': command, 'xml': str(xml), 'log': str(log)}
            record['checks'].append(check)
            print('Running ' + platform + '; evidence: ' + str(evidence), flush=True)
            tick = time.monotonic()
            root = None
            xml_error = None
            try:
                with (evidence / (stem + '-host.log')).open('w') as host:
                    process = subprocess.Popen(command, cwd=ROOT, stdout=subprocess.PIPE,
                                               stderr=subprocess.STDOUT, text=True, env=environment)
                    with process.stdout:
                        for line in process.stdout:
                            host.write(line); host.flush()
                            if line.startswith('unity-run: started '):
                                check['host_admission_seconds'] = time.monotonic() - tick
                    exit_code = process.wait()
                check['exit_code'] = exit_code
            finally:
                check['wall_seconds'] = time.monotonic() - tick
                try:
                    root = ET.parse(xml).getroot()
                except (OSError, ET.ParseError) as error:
                    xml_error = error
                record_timings(check, root)
            record['project_settings'] = settings.finish()
            if args.release_noncampaign and root is not None:
                check['counts'] = {name: root.get(name) for name in ('total', 'passed', 'failed', 'skipped', 'inconclusive')}
                check['explicit_not_run'] = sorted(case.get('fullname') for case in root.iter('test-case')
                                                   if is_explicit_not_run(case))
            if not record['project_settings']['unchanged']:
                raise ValueError('ProjectSettings changed during QA; inspect preserved evidence')
            try:
                if exit_code:
                    raise ValueError(f'{platform} launcher exit {exit_code}')
                if xml_error is not None:
                    raise xml_error
                validated = validate_nunit_run(root, fixtures, args.scope == 'ui', args.release_noncampaign)
                if contract is not None:
                    actual = Counter(name.split('(', 1)[0] for name in validated['tests'])
                    if actual != Counter(contract[platform]):
                        raise ValueError('Incomplete or changed release test contract')
            except (OSError, ValueError, ET.ParseError) as error:
                if not args.release_noncampaign and contract is None:
                    raise
                check.update(result='Failed', error=str(error))
                print(f'{platform} QA FAILED: {error}', flush=True)
            else:
                validated.pop('test_duration_seconds')  # Keep the recorded value, including unknown.
                check.update(validated, result='Passed')
        if args.release_noncampaign or contract is not None:
            final = provenance()
            if final['dirty'] or final['revision'] != record['revision']:
                raise ValueError('Source changed during release qualification; inspect the raw suite results')
        if all(check['result'] == 'Passed' for check in record['checks']):
            record['result'] = 'Passed'
    except (OSError, ValueError, ET.ParseError) as error:
        record['error'] = str(error)
        print('QA FAILED: ' + str(error), flush=True)
    finally:
        record['project_settings'] = settings.finish()
        if not record['project_settings']['unchanged']:
            record['result'] = 'Failed'
        record['wall_seconds'] = time.monotonic() - started
        (evidence / 'result.json').write_text(json.dumps(record, indent=2) + '\n')
        print('QA evidence: ' + str(evidence), flush=True)
    return 0 if record['result'] == 'Passed' else 1


if __name__ == '__main__':
    raise SystemExit(run())
