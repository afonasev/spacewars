"""Exact ordinary Unity release witnesses and additional checks by affected area."""

EDIT = 'Spacewars.Tests.EditMode.'
PLAY = 'Spacewars.Tests.PlayMode.'
LOCAL = 'Spacewars.Input.Tests.OrdinaryLocalPadTests.'


def methods(fixture, **counts):
    return {f'{fixture}.{method}': count for method, count in counts.items()}


CORE = {
    'EditMode': {
        **methods(EDIT + 'PlayableDomainTests',
                  ReadyHeadquartersCreditsNormalizedIncomeEachSecond=1,
                  GroundFireRespectsTheFirstVisibleProjectileContact=6),
        **methods(EDIT + 'TerritoryDomainTests',
                  CaptureDoesNotAccelerateAndContestFreezesThenDecays=1,
                  FoundationDamageSurvivesCompletionAndMinePaysOnlyOnceReady=1),
        **methods(EDIT + 'PlayableProductionTests',
                  SixPaidSlotsRemainWaitingAtCapacityAndCancelRefundsOnce=1,
                  ForeignOrdersAreRejectedAndEnemyProductionIsPrivate=1),
        **methods(EDIT + 'PlayableHoldStopTests',
                  AsyncReplacementOnlyReleasesHoldOnValidRouteAndIllegalAttackKeepsIt=1,
                  HoldPauseQueuedReplacementAndRestartKeepGenerationSafety=1),
        **methods(EDIT + 'TacticalChaseRoutingNativeTests',
                  OrdinaryAttackMoveRestoresCombatInterruptionAndResumesOriginalIntentAfterTargetDeparture=1),
        **methods(EDIT + 'NativeBalanceApplyTests', LiveApplyKeepsPaidProductionAndBuildTermsAcrossSaveRestore=1),
        **methods(EDIT + 'NativeBalanceAiProfileTests', ReleaseExportContainsOneCompleteSnapshotAndLeavesDraftHistoryIntact=1),
        **methods(EDIT + 'LanRoomTests', LobbyCountdownReachesGuestInOrderAndCanBeRestartedAfterRoomChanges=1),
    },
    'PlayMode': {
        **methods('NativeLobbyUiTests',
                  AllAiLobbyStartsViewerAndResetsOnHumanSession=1,
                  QuietStartupFlagSuppressesSourcesBeforePlaybackWithoutChangingSavedGain=1),
        LOCAL + 'TwoHumansHaveIndependentOrdinaryOwners': 1,
        LOCAL + 'SpectatorChatThroughKeyboardAfterHudFocus': 1,
        **methods(PLAY + 'RelayAllMapsOrdinaryTests',
                  BasaltAiReachesAndContestsCentralRelay=1,
                  BasaltHumanCommandReachesAndCapturesCentralRelay=1),
    },
}

AREAS = {
    'ai': {
        'EditMode': methods(EDIT + 'NativeAiTechnologyTests',
                            AllBranches_UsesActualEffectsAndAffectedArmy=3,
                            CoveredDefense_CurrentResearchDeliveryWithDurableNativeThreat=7,
                            CoveredDefense_CurrentArmyDeliveryWithoutTechnologyHold=4,
                            CoveredDefense_ParkedObservedWorkerKeepsWorldAndLifecycleLive=7),
    },
    'combat': {
        'EditMode': {
            **methods(EDIT + 'BalanceResearchContractsTests',
                      StartingProfileOrdersChassisBeforeHullAndKeepsExactSave=1,
                      ParallelResearchSurvivesExactWorldRestoreAndCompletesOnce=1,
                      TowerDefaultsAndDescriptionsStayIndependentOfMobileUnitTuning=1),
            **methods(EDIT + 'GaussTowerTests',
                      StartingProfileShkvalSeparatesDirectAndGroundSplash=1,
                      StartingProfileSkatCosts150AndRepairsFourHpPerSecondAtSixMetres=1,
                      StartingProfileGaussPiercesLightAndHeavyAtItsRangeBoundary=1),
            **methods(EDIT + 'OrbitalEscalationTests', PackagedDefaultUnlocksFourAbilitiesAtItsDamageMilestones=3),
        },
        'PlayMode': {LOCAL + 'ScanCardsAndTabTargetUseLiveAuthority': 1},
    },
    'maps': {
        'PlayMode': {
            PLAY + 'RelayAllMapsOrdinaryTests.PreparedRelayGroundLoadsFromLobbyTwice': 12,
            'AntennaCityPreparedTests.PackagedCityLoadsFromLobbyAndMatchesGeneratedGeometry': 1,
        },
    },
    'navigation': {
        'EditMode': {
            **methods(EDIT + 'TacticalChaseRoutingNativeTests',
                      OrdinaryExplicitAttackSurvivesNaturalHeldCorridorFailureRestoreAndResumesWithoutReissue=1,
                      OrdinaryExplicitAttackChaseRestoresInstalledRouteAndContinuesAfterVisibleTargetMove=1),
            **methods(EDIT + 'NavigationArrivalAuthorityTests',
                      ActualFreshBytesPreserveAttemptOwnerAndOriginScanBoundaries=3,
                      PhysicalProviderAliasesAndDistinctEqualBindingsSurviveTwoLeaseRetirement=2,
                      AttemptOwnerTransferNearCapDoesNotDuplicateGraphOrFieldAndCancellationReleases=1,
                      CaptureWhileProjectionQualificationIsPausedSeesOldAtomicPrefix=2),
        },
    },
    'network': {
        'EditMode': methods(EDIT + 'InternetRoomScenarioTests',
                            LobbyCountdownArrivesOverInternetRoomLink=2,
                            DirectAndRelayPreserveAuthoritativeMatchWithSameSeed=1),
    },
    'ui': {
        'PlayMode': {
            LOCAL + 'HumanAfterBotsUsesOwnOrdinaryPerspectiveFromPreparation': 1,
            LOCAL + 'AiChatPointerFocusPreservesHeightAndCentersDestinationTerrace': 1,
        },
    },
}


def release_contract(areas, ui_methods):
    if len(set(areas)) != len(areas):
        raise ValueError('Select distinct affected release areas')
    contract = {platform: cases.copy() for platform, cases in CORE.items()}
    contract['PlayMode'].update(methods('PlayableUiShellTests', **ui_methods))
    for area in areas:
        for platform, cases in AREAS[area].items():
            contract[platform].update(cases)
    return contract
