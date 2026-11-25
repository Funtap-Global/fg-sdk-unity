using System.Collections.Generic;
using FunGlobalSDK.Analytics.Tracking.Core;
using FunGlobalSDK.Analytics.Tracking.Models;
using FunGlobalSDK.Public.Common;
using FunGlobalSDK.Utils;

namespace FunGlobalSDK.Analytics.Tracking.Public
{
    public class FGTracking
    {
        private FGTrackingOrchestrator _orchestrator;
        private bool _isInitialized;

        public static FGTracking Instance => FGSingleton<FGTracking>.sharedInstance;

        public void InitializeEvent(FGTrackingOrchestrator _orchestrator)
        {
            this._orchestrator = _orchestrator;
            FGEvent.Tracking.LogEvent += LogEvent;
            FGEvent.Tracking.LogEventWithParams += LogEvent;
            FGEvent.Tracking.LogEventWithProvider += LogEvent;
            FGEvent.Tracking.LogEventWithProviders += LogEvent;
            FGEvent.Tracking.LogEventProvider += LogEvent;
            FGEvent.Tracking.LogEventProviders += LogEvent;
            FGEvent.Tracking.SetUserProperties += SetUserProperties;

            _isInitialized = true;
        }

        public void DestroyEvent()
        {
            FGEvent.Tracking.LogEvent -= LogEvent;
            FGEvent.Tracking.LogEventWithParams -= LogEvent;
            FGEvent.Tracking.LogEventWithProvider -= LogEvent;
            FGEvent.Tracking.LogEventWithProviders -= LogEvent;
            FGEvent.Tracking.LogEventProvider -= LogEvent;
            FGEvent.Tracking.LogEventProviders -= LogEvent;
            FGEvent.Tracking.SetUserProperties -= SetUserProperties;
        }


        public void LogEvent(string eventName, Dictionary<string, object> parameters)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            List<FGEvent.ProviderType> providers = new List<FGEvent.ProviderType>();
            providers.Add(FGEvent.ProviderType.Firebase);

            var trackingEvent = new FGTrackingEvent(eventName, providers, parameters);

            _orchestrator.LogEvent(trackingEvent);
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters, FGEvent.ProviderType provider)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            List<FGEvent.ProviderType> providers = new List<FGEvent.ProviderType>();
            providers.Add(provider);

            var trackingEvent = new FGTrackingEvent(eventName, providers, parameters);
            _orchestrator.LogEvent(trackingEvent);
        }

        public void LogEvent(string eventName, Dictionary<string, object> parameters,
            List<FGEvent.ProviderType> providers)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            var trackingEvent = new FGTrackingEvent(eventName, providers, parameters);
            _orchestrator.LogEvent(trackingEvent);
        }

        public void LogEvent(string eventName)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            List<FGEvent.ProviderType> providers = new List<FGEvent.ProviderType>();
            providers.Add(FGEvent.ProviderType.Firebase);
            var trackingEvent = new FGTrackingEvent(eventName, providers);

            _orchestrator.LogEvent(trackingEvent);
        }

        public void LogEvent(string eventName, FGEvent.ProviderType provider)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            List<FGEvent.ProviderType> providers = new List<FGEvent.ProviderType>();
            providers.Add(provider);
            var trackingEvent = new FGTrackingEvent(eventName, providers);

            _orchestrator.LogEvent(trackingEvent);
        }

        public void LogEvent(string eventName, List<FGEvent.ProviderType> providers)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            var trackingEvent = new FGTrackingEvent(eventName, providers);

            _orchestrator.LogEvent(trackingEvent);
        }

        public void SetUserProperties(Dictionary<string, object> userpropertiesParam)
        {
            if (!_isInitialized || _orchestrator == null)
            {
                FGLogHelper.Error($"[FG Tracking] LogEvent failed: FGTracking is isInitialized = {_isInitialized} or " +
                                  $"orchestrator is null = {_orchestrator == null}.");
                return;
            }

            _orchestrator.SetUserProperties(userpropertiesParam);
        }
    }
}