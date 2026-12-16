using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

public sealed class AddMeasurementViewModelTests
{
    private const string PulseWarning = "Nabız normal aralığın üstünde (60–100 bpm). Bu bir tanı değildir.";

    private static async Task<(AddMeasurementViewModel Vm, FakeHumanApi Api)> CreateLoaded()
    {
        var api = new FakeHumanApi();
        var vm = new TestEnv().Add(api);
        await vm.LoadCommand.ExecuteAsync(null);
        return (vm, api);
    }

    [Fact]
    public async Task Load_fetches_types_and_selects_pulse()
    {
        var (vm, _) = await CreateLoaded();

        Assert.Equal(4, vm.Types.Count);
        Assert.Equal(MeasurementType.Pulse, vm.SelectedType?.Type);
        Assert.False(vm.ShowSecondary);
        Assert.Equal("Nabız", vm.ValueLabel);
    }

    [Fact]
    public async Task Tile_and_status_commands_select_and_mark_their_choices()
    {
        var (vm, _) = await CreateLoaded();
        var bp = vm.Types.Single(t => t.Type == MeasurementType.BloodPressure);

        vm.SelectTypeCommand.Execute(bp);
        vm.SelectHealthStatusCommand.Execute(HealthStatus.Poor);

        Assert.Equal(MeasurementType.BloodPressure, vm.SelectedType?.Type);
        Assert.Single(vm.TypeChoices, c => c.IsSelected);
        Assert.True(vm.TypeChoices.Single(c => c.Info.Type == MeasurementType.BloodPressure).IsSelected);
        Assert.Equal(HealthStatus.Poor, vm.SelectedHealthStatus);
        Assert.Single(vm.HealthChoices, c => c.IsSelected);
        Assert.Equal("Kötü", vm.HealthChoices.Single(c => c.IsSelected).Label);
    }

    [Fact]
    public async Task Invalidate_cache_forgets_types_and_header_so_load_fetches_them_again()
    {
        var (vm, _) = await CreateLoaded();

        vm.InvalidateCache();

        Assert.Empty(vm.Types);
        Assert.Empty(vm.TypeChoices);
        Assert.Equal(string.Empty, vm.ElderName);

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(4, vm.Types.Count);
        Assert.Equal(4, vm.TypeChoices.Count);
        Assert.Equal("Ayşe Demir", vm.ElderName);
        Assert.Equal(MeasurementType.Pulse, vm.SelectedType?.Type);
    }

    [Fact]
    public async Task Editing_a_value_clears_only_its_own_error()
    {
        var (vm, api) = await CreateLoaded();
        await vm.SaveCommand.ExecuteAsync(null); // empty value, no status
        Assert.NotNull(vm.ValueError);
        Assert.Null(vm.HealthStatusError);
        Assert.Empty(api.AddRequests);

        vm.ValueText = "118";

        Assert.Null(vm.ValueError);
    }

    [Fact]
    public async Task Selecting_a_health_status_clears_a_server_error_for_it()
    {
        var (vm, _) = await CreateLoaded();
        vm.HealthStatusError = "Geçersiz genel durum.";

        vm.SelectHealthStatusCommand.Execute(HealthStatus.Good);

        Assert.Null(vm.HealthStatusError);
    }

    [Fact]
    public async Task Editing_the_note_clears_the_note_error()
    {
        var (vm, _) = await CreateLoaded();
        vm.Note = new string('a', AddMeasurementViewModel.NoteMaxLength + 1);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.NoteError);

        vm.Note = "ok";

        Assert.Null(vm.NoteError);
    }

    [Fact]
    public async Task Changing_the_measured_time_clears_its_error()
    {
        var (vm, _) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectHealthStatusCommand.Execute(HealthStatus.Good);
        vm.UseCustomTime = true;
        vm.MeasuredAtDate = new DateTime(2026, 12, 2); // after "now" in the fixed test clock
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.MeasuredAtError);

        vm.MeasuredAtTime = new TimeSpan(8, 0, 0);

        Assert.Null(vm.MeasuredAtError);
    }

    [Fact]
    public async Task Changing_the_type_clears_all_field_errors()
    {
        var (vm, _) = await CreateLoaded();
        await vm.SaveCommand.ExecuteAsync(null);
        vm.HealthStatusError = "Geçersiz genel durum.";
        Assert.NotNull(vm.ValueError);

        vm.SelectTypeCommand.Execute(vm.Types.Single(t => t.Type == MeasurementType.BloodSugar));

        Assert.Null(vm.ValueError);
        Assert.Null(vm.HealthStatusError);
    }

    [Fact]
    public async Task Load_fills_elder_header()
    {
        var (vm, _) = await CreateLoaded();

        Assert.Equal("Ayşe Demir", vm.ElderName);
        Assert.Equal("78 yaş", vm.ElderAgeText);
    }

    [Fact]
    public async Task Date_and_time_pickers_edit_the_same_local_time()
    {
        var (vm, _) = await CreateLoaded();

        vm.MeasuredAtDate = new DateTime(2026, 11, 30);
        vm.MeasuredAtTime = new TimeSpan(8, 30, 0);

        Assert.Equal(new DateTime(2026, 11, 30, 8, 30, 0), vm.MeasuredAtLocal);
        Assert.Equal(new DateTime(2026, 11, 30), vm.MeasuredAtDate);
        Assert.Equal(new TimeSpan(8, 30, 0), vm.MeasuredAtTime);
    }

    [Fact]
    public async Task Pulse_118_sets_range_warning_and_normal_value_clears_it()
    {
        var (vm, _) = await CreateLoaded();

        vm.ValueText = "118";
        Assert.Equal(PulseWarning, vm.RangeWarning);

        vm.ValueText = "80";
        Assert.Null(vm.RangeWarning);
    }

    [Fact]
    public async Task Blood_pressure_shows_secondary_and_warns_for_either_value()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);

        Assert.True(vm.ShowSecondary);
        Assert.Equal("Büyük tansiyon", vm.ValueLabel);
        Assert.Equal("Küçük tansiyon", vm.SecondaryLabel);

        vm.ValueText = "120";
        vm.SecondaryValueText = "95";
        Assert.Equal("Küçük tansiyon normal aralığın üstünde (60–90 mmHg). Bu bir tanı değildir.", vm.RangeWarning);

        vm.ValueText = "150";
        vm.SecondaryValueText = "95";
        Assert.Equal(
            "Büyük tansiyon normal aralığın üstünde (90–140 mmHg). Küçük tansiyon normal aralığın üstünde (60–90 mmHg). Bu bir tanı değildir.",
            vm.RangeWarning);
    }

    [Fact]
    public async Task Blood_pressure_without_secondary_sets_error_and_does_not_call_api()
    {
        var (vm, api) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.ValueText = "120";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(vm.SecondaryValueError);
        Assert.Null(vm.ValueError);
        Assert.Empty(api.AddRequests);
    }

    [Theory]
    [InlineData("36,8")]
    [InlineData("36.8")]
    public async Task Temperature_accepts_comma_and_dot(string typed)
    {
        var (vm, api) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.Temperature);
        vm.ValueText = typed;
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        var request = Assert.Single(api.AddRequests);
        Assert.Equal(36.8m, request.Value);
        Assert.Null(vm.ValueError);
    }

    [Fact]
    public async Task Health_status_is_optional_and_is_sent_as_null()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Null(vm.HealthStatusError);
        Assert.Null(Assert.Single(api.AddRequests).HealthStatus);
    }

    [Fact]
    public async Task Tapping_the_selected_health_status_again_clears_it()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectHealthStatusCommand.Execute(HealthStatus.Fair);
        Assert.Equal(HealthStatus.Fair, vm.SelectedHealthStatus);

        vm.SelectHealthStatusCommand.Execute(HealthStatus.Fair);

        Assert.Null(vm.SelectedHealthStatus);
    }

    [Fact]
    public async Task A_successful_save_shows_the_saved_result_and_Add_another_returns_to_the_form()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectTypeCommand.Execute(vm.Types.Single(t => t.Type == MeasurementType.Pulse));
        vm.ValueText = "118";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsSaved);
        Assert.False(vm.IsEditing);
        Assert.Equal("Nabız", vm.Saved!.TypeName);
        Assert.Equal("118", vm.Saved.ValueText);
        Assert.Equal("belirtilmedi", vm.Saved.HealthText.Replace("Genel durum: ", ""));
        Assert.Contains("Bu bir teşhis değildir.", vm.Saved.AccessibleDescription);

        vm.AddAnotherCommand.Execute(null);

        Assert.False(vm.IsSaved);
        Assert.True(vm.IsEditing);
        Assert.Null(vm.SuccessMessage);
    }

    [Fact]
    public void Saved_result_uses_word_and_icon_for_the_flag_and_no_interpretation()
    {
        var info = TestData.Info(MeasurementType.Pulse);
        var high = new Measurement(1, 1, MeasurementType.Pulse, 118, null, "bpm", HealthStatus.Fair, null, TestData.UtcNow, true);
        var ok = high with { Value = 80, IsOutOfRange = false, HealthStatus = null };

        var r1 = SavedResult.Create(high, info, TestData.UtcNow, TestData.Zone);
        var r2 = SavedResult.Create(ok, info, TestData.UtcNow, TestData.Zone);

        Assert.Equal("▲ Yüksek", r1.FlagText);
        Assert.True(r1.IsOutOfRange);
        Assert.Equal("Genel durum: Orta", r1.HealthText);
        Assert.Equal("Belirlenen aralıkta", r2.FlagText);
        Assert.True(r2.IsInRange);
        Assert.Equal("Genel durum: belirtilmedi", r2.HealthText);
        Assert.Equal("Bugün 12:00", r2.WhenText);
    }

    [Fact]
    public async Task Measured_time_in_the_future_is_rejected_without_calling_api()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.UseCustomTime = true;
        vm.MeasuredAtLocal = new DateTime(2026, 12, 1, 12, 30, 0); // 30 minutes after the fake clock

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Ölçüm zamanı gelecekte olamaz.", vm.MeasuredAtError);
        Assert.Empty(api.AddRequests);
    }

    [Fact]
    public async Task Custom_past_time_is_sent_as_utc()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.UseCustomTime = true;
        vm.MeasuredAtLocal = new DateTime(2026, 11, 30, 11, 0, 0); // 11:00 local = 08:00 UTC

        await vm.SaveCommand.ExecuteAsync(null);

        var request = Assert.Single(api.AddRequests);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero), request.MeasuredAt);
    }

    [Fact]
    public async Task Server_validation_error_is_mapped_to_the_value_field()
    {
        var (vm, api) = await CreateLoaded();
        api.AddFailure = new ApiValidationException(
            "Doğrulama hatası",
            new Dictionary<string, string[]>
            {
                ["value"] = ["Nabız 20 ile 250 bpm arasında olmalı."],
                ["somethingElse"] = ["Beklenmeyen alan."],
            });
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Nabız 20 ile 250 bpm arasında olmalı.", vm.ValueError);
        Assert.Equal("Beklenmeyen alan.", vm.FormError);
        Assert.False(vm.IsBusy);
        Assert.Equal("80", vm.ValueText); // the form keeps the input when the server rejects it
    }

    [Fact]
    public async Task Successful_save_resets_the_form_and_sets_success_message()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "118";
        vm.Note = "Merdiven sonrası";
        vm.SelectedHealthStatus = HealthStatus.Fair;

        await vm.SaveCommand.ExecuteAsync(null);

        var request = Assert.Single(api.AddRequests);
        Assert.Equal(118m, request.Value);
        Assert.Equal("Merdiven sonrası", request.Note);
        Assert.Null(request.MeasuredAt); // "now" is left to the server

        Assert.Equal("Ölçüm kaydedildi.", vm.SuccessMessage);
        Assert.Equal(string.Empty, vm.ValueText);
        Assert.Equal(string.Empty, vm.Note);
        Assert.Null(vm.SelectedHealthStatus);
        Assert.Null(vm.RangeWarning);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Note_longer_than_500_characters_is_rejected()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.Note = new string('a', AddMeasurementViewModel.NoteMaxLength + 1);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(vm.NoteError);
        Assert.Empty(api.AddRequests);
        Assert.Equal(-1, vm.NoteRemaining);
    }

    [Fact]
    public async Task Successful_save_publishes_measurement_saved_message()
    {
        var recorder = new MessageRecorder();
        var env = new TestEnv();
        env.Messenger.Register<MeasurementSavedMessage>(recorder);
        var vm = env.Add(new FakeHumanApi());
        await vm.LoadCommand.ExecuteAsync(null);
        vm.SelectedType = vm.Types.First();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        var message = Assert.Single(recorder.Received);
        Assert.Equal(80m, message.Measurement.Value);
        Assert.Equal(ApiOptions.DemoElderId, message.ElderId);
        GC.KeepAlive(recorder); // the messenger holds recipients weakly
    }

    [Fact]
    public async Task Save_in_flight_disables_only_the_command_and_shows_progress_text()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        var gate = new TaskCompletionSource<bool>();
        api.NextAddGate = gate;

        var save = vm.SaveCommand.ExecuteAsync(null);

        Assert.True(vm.IsBusy);
        Assert.Equal("Kaydediliyor…", vm.SaveButtonText);
        Assert.False(vm.SaveCommand.CanExecute(null));

        gate.SetResult(true);
        await save;

        Assert.Equal("Kaydet", vm.SaveButtonText);
        Assert.True(vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task Input_typed_while_saving_is_kept_after_success()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        var gate = new TaskCompletionSource<bool>();
        api.NextAddGate = gate;
        var save = vm.SaveCommand.ExecuteAsync(null);

        vm.ValueText = "92";                // the caregiver starts the next reading
        gate.SetResult(true);
        await save;

        Assert.Equal("92", vm.ValueText);
        Assert.Equal(HealthStatus.Good, vm.SelectedHealthStatus);
        Assert.Equal("Ölçüm kaydedildi.", vm.SuccessMessage);
        Assert.Equal(80m, api.AddRequests.Single().Value);
    }

    [Fact]
    public async Task Untouched_form_is_reset_after_success()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        var gate = new TaskCompletionSource<bool>();
        api.NextAddGate = gate;
        var save = vm.SaveCommand.ExecuteAsync(null);
        gate.SetResult(true);
        await save;

        Assert.Equal(string.Empty, vm.ValueText);
        Assert.Null(vm.SelectedHealthStatus);
        Assert.Equal("Ölçüm kaydedildi.", vm.SuccessMessage);
    }

    [Fact]
    public async Task Time_that_does_not_exist_in_the_zone_is_rejected_without_throwing()
    {
        // Clocks jump forward from 02:00 to 03:00 on the last Sunday of March, so 02:30 does not exist.
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2000, 1, 1), new DateTime(2099, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday));
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Test DST", TimeSpan.FromHours(2), "Test DST", "Test DST", "Test DST (yaz)", new[] { rule });
        var api = new FakeHumanApi();
        var vm = new TestEnv().Add(api, new FixedTimeProvider(TestData.UtcNow, zone));
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.UseCustomTime = true;
        vm.MeasuredAtLocal = new DateTime(2026, 3, 29, 2, 30, 0);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Bu saat geçersiz (saat değişikliği).", vm.MeasuredAtError);
        Assert.Empty(api.AddRequests);
    }

    [Fact]
    public async Task Server_error_without_field_keys_shows_its_title_as_form_error()
    {
        var (vm, api) = await CreateLoaded();
        api.AddFailure = new ApiValidationException("Doğrulama hatası", new Dictionary<string, string[]>());
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Doğrulama hatası", vm.FormError);
    }

    [Fact]
    public async Task Reloading_keeps_the_selected_type_when_the_picker_cleared_it()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.SelectedType = null;

        await vm.LoadCommand.ExecuteAsync(null);

        Assert.Equal(MeasurementType.BloodPressure, vm.SelectedType?.Type);
    }

    [Fact]
    public async Task Input_range_message_drops_decimals_for_whole_limits()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.Temperature);
        vm.ValueText = "50";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Ateş 30 ile 45 °C arasında olmalı.", vm.ValueError);
    }

    [Fact]
    public async Task Editing_a_field_after_success_clears_the_success_message()
    {
        var (vm, _) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.SuccessMessage);

        vm.Note = "yeni not";

        Assert.Null(vm.SuccessMessage);
    }
    [Fact]
    public async Task Failed_validation_reports_the_first_error_field_and_requests_focus()
    {
        var (vm, _) = await CreateLoaded();
        var requested = new List<FormField>();
        vm.ErrorFieldFocusRequested += (_, field) => requested.Add(field);

        // Value empty and no health status: the value field comes first on the page.
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(FormField.Value, vm.FirstErrorField);
        Assert.Equal([FormField.Value], requested);
        Assert.Equal("Kaydedilemedi. Nabız değerini girin.", vm.StatusMessage);
        Assert.True(vm.StatusIsError);
    }

    [Fact]
    public async Task First_error_field_follows_screen_order()
    {
        var (vm, _) = await CreateLoaded();
        vm.ValueText = "80";
        vm.Note = new string('a', AddMeasurementViewModel.NoteMaxLength + 1);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(FormField.Note, vm.FirstErrorField);
    }

    [Fact]
    public async Task Server_field_error_requests_focus_on_that_field()
    {
        var (vm, api) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        api.AddFailure = new ApiValidationException(
            "Doğrulama hatası", new Dictionary<string, string[]> { ["note"] = ["Not geçersiz."] });
        var requested = new List<FormField>();
        vm.ErrorFieldFocusRequested += (_, field) => requested.Add(field);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal([FormField.Note], requested);
    }

    [Fact]
    public async Task Successful_save_requests_no_focus_and_reports_success_as_status()
    {
        var (vm, _) = await CreateLoaded();
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
        var requested = 0;
        vm.ErrorFieldFocusRequested += (_, _) => requested++;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(0, requested);
        Assert.Equal(FormField.None, vm.FirstErrorField);
        Assert.Equal("Ölçüm kaydedildi.", vm.StatusMessage);
        Assert.False(vm.StatusIsError);
    }

    [Fact]
    public async Task Editing_a_field_clears_its_part_of_the_status()
    {
        var (vm, _) = await CreateLoaded();
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.StatusMessage);

        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;

        Assert.Null(vm.StatusMessage);
    }

    private static (AddMeasurementViewModel Vm, FakeHumanApi Api, List<Guid> Issued) CreateWithIds()
    {
        var api = new FakeHumanApi();
        var issued = new List<Guid>();
        var vm = new TestEnv().Add(api, newId: () =>
        {
            var id = Guid.NewGuid();
            issued.Add(id);
            return id;
        });
        return (vm, api, issued);
    }

    private static async Task<(AddMeasurementViewModel Vm, FakeHumanApi Api, List<Guid> Issued)> CreateFilledPulse()
    {
        var (vm, api, issued) = CreateWithIds();
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        return (vm, api, issued);
    }

    [Theory]
    [MemberData(nameof(RetryableFailures))]
    public async Task Retry_of_the_same_form_after_a_failure_reuses_the_client_id(Exception failure)
    {
        var (vm, api, issued) = await CreateFilledPulse();
        api.AddFailure = failure;

        await vm.SaveCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, api.AddRequests.Count);
        Assert.Single(issued);
        Assert.Equal(issued[0], api.AddRequests[0].ClientId);
        Assert.Equal(issued[0], api.AddRequests[1].ClientId);
    }

    public static TheoryData<Exception> RetryableFailures() => new()
    {
        new ApiUnavailableException(new TimeoutException()),
        new ApiRetryableException(),
    };

    [Fact]
    public async Task Service_unavailable_shows_the_retry_message()
    {
        var (vm, api, _) = await CreateFilledPulse();
        api.AddFailure = new ApiRetryableException();

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Sunucu şu anda kaydedemedi, tekrar deneyin.", vm.FormError);
    }

    [Fact]
    public async Task Changing_the_form_after_a_failure_creates_a_new_client_id()
    {
        var (vm, api, issued) = await CreateFilledPulse();
        api.AddFailure = new ApiUnavailableException();
        await vm.SaveCommand.ExecuteAsync(null);

        vm.ValueText = "73";
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, issued.Count);
        Assert.Equal(issued[0], api.AddRequests[0].ClientId);
        Assert.Equal(issued[1], api.AddRequests[1].ClientId);
        Assert.NotEqual(issued[0], issued[1]);
    }

    [Fact]
    public async Task A_new_client_id_is_used_after_a_successful_save()
    {
        var (vm, api, issued) = await CreateFilledPulse();
        await vm.SaveCommand.ExecuteAsync(null);

        // The same content again is a second reading, not a retry.
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, api.AddRequests.Count);
        Assert.NotEqual(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
        Assert.Equal(issued, api.AddRequests.Select(r => r.ClientId!.Value));
        Assert.Equal(api.AddRequests[0].ClientId, api.Measurements[0].ClientId);
    }

    [Fact]
    public async Task Conflict_422_shows_the_server_detail_and_the_next_tap_gets_a_new_client_id()
    {
        var (vm, api, issued) = await CreateFilledPulse();
        const string detail = "Bu kayıt kimliği farklı bir ölçüm için kullanılmış.";
        api.AddFailure = new ApiConflictException(detail);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Kaydedilemedi, lütfen tekrar deneyin.", vm.FormError);
        Assert.Equal("Kaydedilemedi, lütfen tekrar deneyin.", vm.StatusMessage);

        api.AddFailure = null;
        await vm.SaveCommand.ExecuteAsync(null); // same content, new key

        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
        Assert.Null(vm.FormError);
    }

    [Theory]
    [InlineData("120", "120")]
    [InlineData("100", "120")]
    public async Task Blood_pressure_systolic_must_be_greater_than_diastolic(string systolic, string diastolic)
    {
        var (vm, api) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.ValueText = systolic;
        vm.SecondaryValueText = diastolic;
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Küçük tansiyon, büyük tansiyondan küçük olmalı.", vm.SecondaryValueError);
        Assert.Equal(FormField.SecondaryValue, vm.FirstErrorField);
        Assert.Empty(api.AddRequests);
    }

    [Fact]
    public async Task Blood_pressure_one_above_diastolic_is_accepted()
    {
        var (vm, api) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.ValueText = "121";
        vm.SecondaryValueText = "120";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Null(vm.SecondaryValueError);
        Assert.Single(api.AddRequests);
    }

    [Theory]
    [InlineData("118", "Nabız normal aralığın üstünde (60–100 bpm). Bu bir tanı değildir.")]
    [InlineData("45", "Nabız normal aralığın altında (60–100 bpm). Bu bir tanı değildir.")]
    [InlineData("80", null)]
    public async Task Pulse_warning_names_the_direction(string text, string? expected)
    {
        var (vm, _) = await CreateLoaded();

        vm.ValueText = text;

        Assert.Equal(expected, vm.RangeWarning);
    }

    [Fact]
    public async Task Blood_pressure_warning_gives_the_direction_per_value()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);

        vm.ValueText = "120";
        vm.SecondaryValueText = "50";
        Assert.Equal("Küçük tansiyon normal aralığın altında (60–90 mmHg). Bu bir tanı değildir.", vm.RangeWarning);

        vm.ValueText = "150";
        vm.SecondaryValueText = "50";
        Assert.Equal(
            "Büyük tansiyon normal aralığın üstünde (90–140 mmHg). Küçük tansiyon normal aralığın altında (60–90 mmHg). Bu bir tanı değildir.",
            vm.RangeWarning);

        vm.ValueText = "120";
        vm.SecondaryValueText = "80";
        Assert.Null(vm.RangeWarning);
    }

    private static (AddMeasurementViewModel Vm, FakeHumanApi Api, List<Guid> Issued, FixedTimeProvider Time) CreateTimed()
    {
        var api = new FakeHumanApi();
        var time = TestData.Time();
        var issued = new List<Guid>();
        var vm = new TestEnv().Add(api, time, newId: () =>
        {
            var id = Guid.NewGuid();
            issued.Add(id);
            return id;
        });
        return (vm, api, issued, time);
    }

    private static async Task<(AddMeasurementViewModel Vm, FakeHumanApi Api, List<Guid> Issued, FixedTimeProvider Time)> FailedPulseSave()
    {
        var (vm, api, issued, time) = CreateTimed();
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        api.AddFailure = new ApiUnavailableException();
        await vm.SaveCommand.ExecuteAsync(null);
        return (vm, api, issued, time);
    }

    [Fact]
    public async Task Double_tap_while_saving_sends_one_request()
    {
        var (vm, api, issued) = await CreateFilledPulse();
        var gate = new TaskCompletionSource<bool>();
        api.NextAddGate = gate;

        var first = vm.SaveCommand.ExecuteAsync(null);
        var secondCanRun = vm.SaveCommand.CanExecute(null);
        await vm.SaveCommand.ExecuteAsync(null);
        gate.SetResult(true);
        await first;

        Assert.False(secondCanRun);
        Assert.Single(api.AddRequests);
        Assert.Single(issued);
    }

    [Fact]
    public async Task Custom_time_unchanged_reuses_the_id_and_changed_time_issues_a_new_one()
    {
        var (vm, api, issued, _) = CreateTimed();
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.UseCustomTime = true;
        vm.MeasuredAtLocal = vm.MeasuredAtLocal.AddMinutes(-30);
        api.AddFailure = new ApiUnavailableException();

        await vm.SaveCommand.ExecuteAsync(null);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Single(issued);
        Assert.Equal(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);

        vm.MeasuredAtLocal = vm.MeasuredAtLocal.AddMinutes(-5);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[1].ClientId, api.AddRequests[2].ClientId);
    }

    [Fact]
    public async Task Validation_error_400_keeps_the_pending_id()
    {
        var (vm, api, issued) = await CreateFilledPulse();
        api.AddFailure = new ApiValidationException(
            "Doğrulama hatası", new Dictionary<string, string[]> { ["note"] = ["Hata."] });

        await vm.SaveCommand.ExecuteAsync(null);
        api.AddFailure = null;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Single(issued);
        Assert.Equal(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
    }

    [Fact]
    public async Task Any_edit_after_a_failure_issues_a_new_id_even_when_restored_to_the_same_values()
    {
        var (vm, api, issued, _) = await FailedPulseSave();

        vm.ValueText = "73";
        vm.ValueText = "72"; // back to the same content
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
    }

    [Fact]
    public async Task Note_edit_a_then_a_space_counts_as_an_edit_and_issues_a_new_id()
    {
        var (vm, api, issued, _) = CreateTimed();
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        vm.Note = "a";
        api.AddFailure = new ApiUnavailableException();
        await vm.SaveCommand.ExecuteAsync(null);

        vm.Note = "a "; // trims to the same request, but the user edited the form
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
    }

    [Fact]
    public async Task Type_change_after_a_failure_issues_a_new_id()
    {
        var (vm, api, issued, _) = await FailedPulseSave();

        vm.SelectedType = TestData.Info(MeasurementType.Temperature);
        vm.SelectedType = TestData.Info(MeasurementType.Pulse);
        vm.ValueText = "72";
        vm.SelectedHealthStatus = HealthStatus.Good;
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[0].ClientId, api.AddRequests[1].ClientId);
    }

    [Fact]
    public async Task Pending_id_expires_after_ten_minutes()
    {
        var (vm, api, issued, time) = await FailedPulseSave();
        time.Advance(TimeSpan.FromMinutes(9));
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Single(issued); // still within 10 minutes

        time.Advance(TimeSpan.FromMinutes(11));
        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, issued.Count);
        Assert.NotEqual(api.AddRequests[1].ClientId, api.AddRequests[2].ClientId);
    }

    [Fact]
    public async Task Blood_pressure_order_message_is_hidden_when_the_primary_value_is_invalid()
    {
        var (vm, api) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.ValueText = "abc";
        vm.SecondaryValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(vm.ValueError);
        Assert.Null(vm.SecondaryValueError);
        Assert.Empty(api.AddRequests);
    }

    [Fact]
    public async Task Blood_pressure_order_message_is_hidden_when_the_secondary_is_out_of_input_range()
    {
        var (vm, _) = await CreateLoaded();
        vm.SelectedType = TestData.Info(MeasurementType.BloodPressure);
        vm.ValueText = "100";
        vm.SecondaryValueText = "250"; // above the 200 input max and above the systolic
        vm.SelectedHealthStatus = HealthStatus.Good;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(vm.SecondaryValueError);
        Assert.NotEqual(AddMeasurementViewModel.BloodPressureOrderMessage, vm.SecondaryValueError);
    }
}
