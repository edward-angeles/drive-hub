export function bindVehicleSelects(config) {
    const run = () => initVehicleSelects(config);

    if (document.readyState === "loading")
        document.addEventListener("DOMContentLoaded", run);
    else
        run();
}

async function initVehicleSelects(config) {
    const yearSelect = document.getElementById(config.yearId);
    const makeSelect = document.getElementById(config.makeId);
    const modelSelect = document.getElementById(config.modelId);

    if (!yearSelect || !makeSelect || !modelSelect) {
        if (config.missingMessage)
            console.error(config.missingMessage);
        return;
    }

    const savedMakeId = config.savedMakeId ?? "";
    const savedModelId = config.savedModelId ?? "";
    let modelRequestNumber = 0;

    function resetSelect(select, label) {
        select.replaceChildren(new Option(label, ""));
    }

    function getValue(item, ...names) {
        for (const name of names) {
            if (item[name] !== undefined && item[name] !== null)
                return item[name];
        }

        return null;
    }

    function remember(select, selectedId) {
        if (!selectedId)
            return;

        if (config.strictSelection) {
            const listed = Array.from(select.options)
                .some(option => option.value === selectedId);

            if (!listed)
                return;
        }

        select.value = selectedId;
    }

    function httpError(template, status) {
        return new Error(template.replace("{status}", status));
    }

    function logCount(select, noun) {
        if (!noun)
            return;

        console.log(
            "Drive Hub: Loaded",
            select.options.length - 1,
            noun);
    }

    async function loadMakes(selectedId = "") {
        resetSelect(makeSelect, config.labels.loadingMakes);
        resetSelect(modelSelect, config.labels.modelsPlaceholder);

        try {
            const response = await fetch("/api/vehicles/makes");

            if (!response.ok)
                throw httpError(config.errors.makesHttp, response.status);

            const makes = await response.json();

            if (!Array.isArray(makes))
                throw new Error(config.errors.makesInvalid);

            resetSelect(makeSelect, config.labels.makesReady);

            for (const make of makes) {
                const name = getValue(make, "makeName", "MakeName", "Make_Name");
                const id = getValue(make, "makeId", "MakeId", "Make_ID");

                if (name == null || id == null)
                    continue;

                makeSelect.add(new Option(name, String(id)));
            }

            remember(makeSelect, selectedId);
            logCount(makeSelect, config.makesCountLabel);
        } catch (error) {
            console.error(config.errors.makesLog, error);
            resetSelect(makeSelect, config.labels.makesFailed);
        }
    }

    async function loadModels(selectedId = "") {
        const requestNumber = ++modelRequestNumber;

        resetSelect(modelSelect, config.labels.modelsPlaceholder);

        if (!yearSelect.value || !makeSelect.value)
            return;

        resetSelect(modelSelect, config.labels.loadingModels);

        const makeId = encodeURIComponent(makeSelect.value);
        const year = encodeURIComponent(yearSelect.value);
        const url = `/api/vehicles/models?makeId=${makeId}&year=${year}`;

        try {
            const response = await fetch(url);

            if (!response.ok)
                throw httpError(config.errors.modelsHttp, response.status);

            const models = await response.json();

            if (!Array.isArray(models))
                throw new Error(config.errors.modelsInvalid);

            if (requestNumber !== modelRequestNumber)
                return;

            resetSelect(modelSelect, config.labels.modelsPlaceholder);

            for (const model of models) {
                const name = getValue(model, "modelName", "ModelName", "Model_Name");
                const id = getValue(model, "modelId", "ModelId", "Model_ID");

                if (name == null || id == null)
                    continue;

                modelSelect.add(new Option(name, String(id)));
            }

            remember(modelSelect, selectedId);
            logCount(modelSelect, config.modelsCountLabel);
        } catch (error) {
            if (requestNumber !== modelRequestNumber)
                return;

            console.error(config.errors.modelsLog, error);
            resetSelect(modelSelect, config.labels.modelsFailed);
        }
    }

    yearSelect.addEventListener("change", () => {
        loadModels();
    });

    makeSelect.addEventListener("change", () => {
        loadModels();
    });

    await loadMakes(savedMakeId);

    if (yearSelect.value && makeSelect.value)
        await loadModels(savedModelId);
}
