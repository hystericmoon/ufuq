package app.ufuq.android.ui.companion

import android.content.Intent
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.Add
import androidx.compose.material.icons.rounded.AttachFile
import androidx.compose.material.icons.rounded.Close
import androidx.compose.material.icons.rounded.Code
import androidx.compose.material.icons.rounded.ContentCopy
import androidx.compose.material.icons.rounded.ContentPaste
import androidx.compose.material.icons.rounded.DeleteOutline
import androidx.compose.material.icons.rounded.Description
import androidx.compose.material.icons.rounded.EditNote
import androidx.compose.material.icons.rounded.FileUpload
import androidx.compose.material.icons.rounded.Image
import androidx.compose.material.icons.rounded.Link
import androidx.compose.material.icons.rounded.PhotoLibrary
import androidx.compose.material.icons.rounded.PushPin
import androidx.compose.material.icons.rounded.Search
import androidx.compose.material.icons.rounded.Share
import androidx.compose.material.icons.rounded.StickyNote2
import androidx.compose.material.icons.rounded.Upcoming
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.minimumInteractiveComponentSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import coil.compose.AsyncImage
import app.ufuq.android.R
import app.ufuq.android.data.ClipboardEntity
import app.ufuq.android.data.QuickNoteEntity
import app.ufuq.android.data.ShelfItemEntity
import app.ufuq.android.ui.companion.CompanionSyncUiState
import app.ufuq.android.ui.components.DroppyCapsuleButton
import app.ufuq.android.ui.components.DroppyFilterOption
import app.ufuq.android.ui.components.DroppyPillFilterRow
import app.ufuq.android.ui.components.DroppySegmentedPill
import app.ufuq.android.ui.components.DroppySwipeToDelete
import app.ufuq.android.ui.components.EmptyGlassState
import app.ufuq.android.ui.components.GlassCard
import app.ufuq.android.ui.components.SectionHeader
import app.ufuq.android.ui.components.SpatialDropzone
import app.ufuq.android.ui.components.formatFileSize
import app.ufuq.android.ui.components.formatRelativeTime
import app.ufuq.android.ui.theme.JetBrainsMonoFamily
import app.ufuq.android.ui.theme.LocalUfuqColors

private enum class TrayShelfFilter(val label: String) {
    ALL("All"),
    MEDIA("Media"),
    FILES("Files"),
    LINKS("Links"),
}

private enum class TrayClipFilter(val label: String) {
    ALL("All"),
    PINNED("Pinned"),
    LINK("Links"),
    CODE("Code"),
}

/**
 * Unified Spatial Tray Screen:
 * Combines Beam Shelf, Clipboard History, and Quick Notes under one sculptural
 * DroppySegmentedPill on phones and a 2-pane adaptive canvas on tablets (>= 720dp).
 */
@Composable
fun TrayScreen(
    syncState: CompanionSyncUiState,
    activePaneIndex: Int,
    onSelectPane: (Int) -> Unit,
    shelfItems: List<ShelfItemEntity>,
    clipboardItems: List<ClipboardEntity>,
    notes: List<QuickNoteEntity>,
    onStageUris: (List<Uri>) -> Unit,
    onStageText: (String) -> Unit,
    onToggleShelfPin: (ShelfItemEntity) -> Unit,
    onDeleteShelfItem: (ShelfItemEntity) -> Unit,
    onClearUnpinnedShelf: () -> Unit,
    onCaptureClipboard: () -> Unit,
    onAddManualClip: (String) -> Unit,
    onCopyText: (String) -> Unit,
    onToggleClipPin: (ClipboardEntity) -> Unit,
    onDeleteClip: (ClipboardEntity) -> Unit,
    onClearUnpinnedClips: () -> Unit,
    onSaveNote: (id: Long?, title: String, body: String, pinned: Boolean) -> Unit,
    onToggleNotePin: (QuickNoteEntity) -> Unit,
    onDeleteNote: (QuickNoteEntity) -> Unit,
    onBeamShelfItem: (ShelfItemEntity) -> Unit = {},
    onBeamClip: (ClipboardEntity) -> Unit = {},
    onBeamNote: (QuickNoteEntity) -> Unit = {},
    modifier: Modifier = Modifier,
) {
    var showTextBeamDialog by rememberSaveable { mutableStateOf(false) }
    var showAddClipDialog by rememberSaveable { mutableStateOf(false) }
    var showCreateNoteDialog by rememberSaveable { mutableStateOf(false) }
    var editingNote by remember { mutableStateOf<QuickNoteEntity?>(null) }

    BoxWithConstraints(modifier = modifier.fillMaxSize()) {
        val isWide = maxWidth >= 720.dp
        if (isWide) {
            var wideRightPane by rememberSaveable { mutableStateOf(0) }
            Row(
                modifier = Modifier
                    .fillMaxSize()
                    .padding(horizontal = 16.dp),
                horizontalArrangement = Arrangement.spacedBy(16.dp),
            ) {
                BeamPane(
                    syncState = syncState,
                    shelfItems = shelfItems,
                    onStageUris = onStageUris,
                    onOpenLinkDialog = { showTextBeamDialog = true },
                    onTogglePin = onToggleShelfPin,
                    onDeleteItem = onDeleteShelfItem,
                    onClearUnpinned = onClearUnpinnedShelf,
                    onCopyText = onCopyText,
                    onBeamItem = onBeamShelfItem,
                    horizontalPadding = 0.dp,
                    modifier = Modifier.weight(1f),
                )
                Column(modifier = Modifier.weight(1f)) {
                    DroppySegmentedPill(
                        options = listOf("Clips", "Notes"),
                        selectedIndex = wideRightPane,
                        onSelect = { wideRightPane = it },
                        testTagPrefix = "tray_wide_segment",
                        modifier = Modifier.padding(top = 8.dp, bottom = 6.dp),
                    )
                    if (wideRightPane == 0) {
                        ClipsPane(
                            items = clipboardItems,
                            onCaptureClipboard = onCaptureClipboard,
                            onOpenManualAdd = { showAddClipDialog = true },
                            onCopyText = onCopyText,
                            onTogglePin = onToggleClipPin,
                            onDelete = onDeleteClip,
                            onClearUnpinned = onClearUnpinnedClips,
                            onBeamClip = onBeamClip,
                            horizontalPadding = 0.dp,
                            modifier = Modifier.weight(1f),
                        )
                    } else {
                        NotesPane(
                            notes = notes,
                            onCreateNote = { showCreateNoteDialog = true },
                            onEditNote = { editingNote = it },
                            onTogglePin = onToggleNotePin,
                            onDelete = onDeleteNote,
                            onCopyText = onCopyText,
                            onBeamNote = onBeamNote,
                            horizontalPadding = 0.dp,
                            modifier = Modifier.weight(1f),
                        )
                    }
                }
            }
        } else {
            val traySegments = remember { listOf("Beam", "Clips", "Notes") }
            Column(modifier = Modifier.fillMaxSize()) {
                DroppySegmentedPill(
                    options = traySegments,
                    selectedIndex = activePaneIndex,
                    onSelect = onSelectPane,
                    testTagPrefix = "tray_segment",
                    modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp),
                )

                Box(modifier = Modifier.weight(1f)) {
                    when (activePaneIndex.coerceIn(0, 2)) {
                        0 -> BeamPane(
                            syncState = syncState,
                            shelfItems = shelfItems,
                            onStageUris = onStageUris,
                            onOpenLinkDialog = { showTextBeamDialog = true },
                            onTogglePin = onToggleShelfPin,
                            onDeleteItem = onDeleteShelfItem,
                            onClearUnpinned = onClearUnpinnedShelf,
                            onCopyText = onCopyText,
                            onBeamItem = onBeamShelfItem,
                            modifier = Modifier.fillMaxSize(),
                        )

                        1 -> ClipsPane(
                            items = clipboardItems,
                            onCaptureClipboard = onCaptureClipboard,
                            onOpenManualAdd = { showAddClipDialog = true },
                            onCopyText = onCopyText,
                            onTogglePin = onToggleClipPin,
                            onDelete = onDeleteClip,
                            onClearUnpinned = onClearUnpinnedClips,
                            onBeamClip = onBeamClip,
                            modifier = Modifier.fillMaxSize(),
                        )

                        else -> NotesPane(
                            notes = notes,
                            onCreateNote = { showCreateNoteDialog = true },
                            onEditNote = { editingNote = it },
                            onTogglePin = onToggleNotePin,
                            onDelete = onDeleteNote,
                            onCopyText = onCopyText,
                            onBeamNote = onBeamNote,
                            modifier = Modifier.fillMaxSize(),
                        )
                    }
                }
            }
        }
    }

    if (showTextBeamDialog) {
        var textInput by rememberSaveable { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showTextBeamDialog = false },
            containerColor = MaterialTheme.colorScheme.surfaceContainerHigh,
            title = { Text("Stage Link or Snippet") },
            text = {
                OutlinedTextField(
                    value = textInput,
                    onValueChange = { textInput = it },
                    label = { Text("Link or text") },
                    placeholder = { Text("https://… or snippet to stage") },
                    minLines = 3,
                    maxLines = 6,
                    shape = RoundedCornerShape(16.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .testTag("stage_text_input"),
                )
            },
            confirmButton = {
                DroppyCapsuleButton(
                    label = "Stage",
                    enabled = textInput.isNotBlank(),
                    onClick = {
                        onStageText(textInput)
                        showTextBeamDialog = false
                    },
                    modifier = Modifier.testTag("confirm_stage_text_button"),
                )
            },
            dismissButton = {
                TextButton(onClick = { showTextBeamDialog = false }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    if (showAddClipDialog) {
        var clipDraft by rememberSaveable { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { showAddClipDialog = false },
            containerColor = MaterialTheme.colorScheme.surfaceContainerHigh,
            title = { Text("Save Clipboard Snippet") },
            text = {
                OutlinedTextField(
                    value = clipDraft,
                    onValueChange = { clipDraft = it },
                    label = { Text("Snippet") },
                    placeholder = { Text("Paste text, command, or URL…") },
                    minLines = 3,
                    maxLines = 6,
                    shape = RoundedCornerShape(16.dp),
                    modifier = Modifier
                        .fillMaxWidth()
                        .testTag("manual_clip_input"),
                )
            },
            confirmButton = {
                DroppyCapsuleButton(
                    label = stringResource(R.string.action_save),
                    enabled = clipDraft.isNotBlank(),
                    onClick = {
                        onAddManualClip(clipDraft)
                        showAddClipDialog = false
                    },
                    modifier = Modifier.testTag("confirm_manual_clip_button"),
                )
            },
            dismissButton = {
                TextButton(onClick = { showAddClipDialog = false }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    if (showCreateNoteDialog || editingNote != null) {
        val target = editingNote
        var title by rememberSaveable(target?.id) { mutableStateOf(target?.title.orEmpty()) }
        var body by rememberSaveable(target?.id) { mutableStateOf(target?.body.orEmpty()) }

        AlertDialog(
            onDismissRequest = {
                showCreateNoteDialog = false
                editingNote = null
            },
            containerColor = MaterialTheme.colorScheme.surfaceContainerHigh,
            title = { Text(if (target == null) "New Quick Note" else "Edit Quick Note") },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(
                        value = title,
                        onValueChange = { title = it },
                        label = { Text("Title") },
                        singleLine = true,
                        shape = RoundedCornerShape(14.dp),
                        modifier = Modifier
                            .fillMaxWidth()
                            .testTag("note_title_input"),
                    )
                    OutlinedTextField(
                        value = body,
                        onValueChange = { body = it },
                        label = { Text("Note") },
                        minLines = 4,
                        maxLines = 8,
                        shape = RoundedCornerShape(14.dp),
                        modifier = Modifier
                            .fillMaxWidth()
                            .testTag("note_body_input"),
                    )
                }
            },
            confirmButton = {
                DroppyCapsuleButton(
                    label = stringResource(R.string.action_save),
                    enabled = title.isNotBlank() || body.isNotBlank(),
                    onClick = {
                        onSaveNote(target?.id, title, body, target?.isPinned ?: false)
                        showCreateNoteDialog = false
                        editingNote = null
                    },
                    modifier = Modifier.testTag("save_note_button"),
                )
            },
            dismissButton = {
                TextButton(
                    onClick = {
                        showCreateNoteDialog = false
                        editingNote = null
                    },
                ) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }
}

@Composable
private fun BeamPane(
    syncState: CompanionSyncUiState,
    shelfItems: List<ShelfItemEntity>,
    onStageUris: (List<Uri>) -> Unit,
    onOpenLinkDialog: () -> Unit,
    onTogglePin: (ShelfItemEntity) -> Unit,
    onDeleteItem: (ShelfItemEntity) -> Unit,
    onClearUnpinned: () -> Unit,
    onCopyText: (String) -> Unit,
    onBeamItem: (ShelfItemEntity) -> Unit = {},
    horizontalPadding: androidx.compose.ui.unit.Dp = 16.dp,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val ufuq = LocalUfuqColors.current
    var activeFilter by rememberSaveable { mutableStateOf(TrayShelfFilter.ALL) }
    val filterOptions = remember {
        TrayShelfFilter.entries.map {
            DroppyFilterOption(it, it.label, "shelf_filter_${it.name.lowercase()}")
        }
    }

    // Zero-permission Android Photo Picker (Google Play Policy compliant)
    val photoPicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.PickMultipleVisualMedia(maxItems = 10),
    ) { uris ->
        if (uris.isNotEmpty()) onStageUris(uris)
    }

    // Zero-permission SAF Document Picker (Google Play Policy compliant)
    val documentPicker = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenMultipleDocuments(),
    ) { uris ->
        if (uris.isNotEmpty()) onStageUris(uris)
    }

    val filtered = remember(shelfItems, activeFilter) {
        shelfItems.filter { item ->
            when (activeFilter) {
                TrayShelfFilter.ALL -> true
                TrayShelfFilter.MEDIA -> item.mimeType.startsWith("image/") || item.mimeType.startsWith("video/")
                TrayShelfFilter.FILES -> !item.mimeType.startsWith("image/") &&
                    !item.mimeType.startsWith("video/") &&
                    !item.mimeType.startsWith("text/")
                TrayShelfFilter.LINKS -> item.mimeType.startsWith("text/")
            }
        }
    }

    LazyColumn(
        modifier = modifier,
        contentPadding = PaddingValues(start = horizontalPadding, end = horizontalPadding, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item(key = "beam_dropzone") {
            SpatialDropzone(accentColor = ufuq.selectionBlue) {
                Column(
                    modifier = Modifier.fillMaxWidth(),
                    verticalArrangement = Arrangement.spacedBy(14.dp),
                ) {
                    Row(
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(12.dp),
                    ) {
                        Box(
                            modifier = Modifier
                                .size(44.dp)
                                .clip(CircleShape)
                                .background(ufuq.selectionBlue.copy(alpha = 0.16f)),
                            contentAlignment = Alignment.Center,
                        ) {
                            Icon(
                                imageVector = Icons.Rounded.FileUpload,
                                contentDescription = null,
                                tint = ufuq.selectionBlue,
                                modifier = Modifier.size(22.dp),
                            )
                        }
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = "Spatial Beam Shelf",
                                style = MaterialTheme.typography.titleMedium,
                            )
                            Text(
                                text = when (syncState) {
                                    is CompanionSyncUiState.Live -> "Staging on phone · ${syncState.hostName} live"
                                    else -> "Drop photos, files, or share from any app"
                                },
                                style = MaterialTheme.typography.bodySmall,
                                color = ufuq.mutedText,
                            )
                        }
                    }

                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        DroppyCapsuleButton(
                            label = "Photos",
                            icon = Icons.Rounded.PhotoLibrary,
                            primary = true,
                            onClick = {
                                photoPicker.launch(
                                    PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo),
                                )
                            },
                            modifier = Modifier
                                .weight(1f)
                                .testTag("beam_pick_photos_button"),
                        )
                        DroppyCapsuleButton(
                            label = "Files",
                            icon = Icons.Rounded.AttachFile,
                            primary = false,
                            onClick = { documentPicker.launch(arrayOf("*/*")) },
                            modifier = Modifier
                                .weight(1f)
                                .testTag("beam_pick_files_button"),
                        )
                        DroppyCapsuleButton(
                            label = null,
                            icon = Icons.Rounded.Link,
                            contentDescription = "Stage link or text",
                            primary = false,
                            onClick = onOpenLinkDialog,
                            modifier = Modifier.testTag("beam_add_link_button"),
                        )
                    }
                }
            }
        }

        item(key = "shelf_filters") {
            Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                SectionHeader(
                    title = "Staged (${filtered.size})",
                    trailingLabel = if (shelfItems.any { !it.isPinned }) "Clear Unpinned" else null,
                    onTrailingClick = onClearUnpinned,
                )
                DroppyPillFilterRow(
                    options = filterOptions,
                    selected = activeFilter,
                    onSelect = { activeFilter = it },
                )
            }
        }

        if (filtered.isEmpty()) {
            item(key = "shelf_empty") {
                EmptyGlassState(
                    icon = Icons.Rounded.Upcoming,
                    title = "Tray is Clear",
                    description = "Pick photos, attach documents, or tap Share in any Android app and choose Ufuq Companion.",
                    accent = ufuq.selectionBlue,
                    actionLabel = "Stage Link or Snippet",
                    actionTestTag = "empty_stage_text_button",
                    onAction = onOpenLinkDialog,
                )
            }
        } else {
            items(filtered, key = { it.id }) { item ->
                DroppySwipeToDelete(onDelete = { onDeleteItem(item) }) {
                    TrayShelfCard(
                        item = item,
                        onTogglePin = { onTogglePin(item) },
                        onDelete = { onDeleteItem(item) },
                        onShare = {
                            val shareIntent = Intent(Intent.ACTION_SEND).apply {
                                if (item.uriString != null) {
                                    type = item.mimeType
                                    putExtra(Intent.EXTRA_STREAM, Uri.parse(item.uriString))
                                    addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
                                } else {
                                    type = "text/plain"
                                    putExtra(Intent.EXTRA_TEXT, item.textContent ?: item.title)
                                }
                            }
                            context.startActivity(Intent.createChooser(shareIntent, "Share from Ufuq Shelf"))
                        },
                        onCopy = item.textContent?.let { text -> { onCopyText(text) } },
                        onBeam = { onBeamItem(item) },
                    )
                }
            }
        }
    }
}

@Composable
private fun TrayShelfCard(
    item: ShelfItemEntity,
    onTogglePin: () -> Unit,
    onDelete: () -> Unit,
    onShare: () -> Unit,
    onCopy: (() -> Unit)?,
    onBeam: () -> Unit,
) {
    val ufuq = LocalUfuqColors.current
    val isImage = item.mimeType.startsWith("image/") && item.uriString != null

    GlassCard(accentGlow = if (item.isPinned) ufuq.selectionBlue else null) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            if (isImage) {
                AsyncImage(
                    model = Uri.parse(item.uriString),
                    contentDescription = item.title,
                    contentScale = ContentScale.Crop,
                    modifier = Modifier
                        .size(54.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(ufuq.glassControl),
                )
            } else {
                Box(
                    modifier = Modifier
                        .size(48.dp)
                        .clip(RoundedCornerShape(14.dp))
                        .background(ufuq.horizonCyan.copy(alpha = 0.14f)),
                    contentAlignment = Alignment.Center,
                ) {
                    Icon(
                        imageVector = when {
                            item.mimeType.startsWith("image/") -> Icons.Rounded.Image
                            item.mimeType == "text/uri-list" -> Icons.Rounded.Link
                            else -> Icons.Rounded.Description
                        },
                        contentDescription = null,
                        tint = ufuq.horizonCyan,
                    )
                }
            }

            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = item.title,
                    style = MaterialTheme.typography.titleSmall,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                if (!item.textContent.isNullOrBlank()) {
                    Text(
                        text = item.textContent,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 2,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                Text(
                    text = "${formatFileSize(item.byteSize)} · ${item.sourceLabel} · ${formatRelativeTime(item.createdAtMillis)}",
                    style = MaterialTheme.typography.labelSmall,
                    color = ufuq.mutedText,
                )
            }
        }

        Spacer(Modifier.height(8.dp))
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.End,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            if (onCopy != null) {
                IconButton(onClick = onCopy, modifier = Modifier.minimumInteractiveComponentSize()) {
                    Icon(
                        imageVector = Icons.Rounded.ContentCopy,
                        contentDescription = stringResource(R.string.action_copy),
                        tint = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            IconButton(onClick = onBeam, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.FileUpload,
                    contentDescription = "Beam to Mac",
                    tint = ufuq.horizonCyan,
                )
            }
            IconButton(onClick = onShare, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.Share,
                    contentDescription = stringResource(R.string.action_share),
                    tint = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            IconButton(onClick = onTogglePin, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.PushPin,
                    contentDescription = stringResource(R.string.action_pin),
                    tint = if (item.isPinned) ufuq.selectionBlue else ufuq.mutedText,
                )
            }
            IconButton(onClick = onDelete, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.DeleteOutline,
                    contentDescription = stringResource(R.string.action_delete),
                    tint = ufuq.critical,
                )
            }
        }
    }
}

@Composable
private fun ClipsPane(
    items: List<ClipboardEntity>,
    onCaptureClipboard: () -> Unit,
    onOpenManualAdd: () -> Unit,
    onCopyText: (String) -> Unit,
    onTogglePin: (ClipboardEntity) -> Unit,
    onDelete: (ClipboardEntity) -> Unit,
    onClearUnpinned: () -> Unit,
    onBeamClip: (ClipboardEntity) -> Unit = {},
    horizontalPadding: androidx.compose.ui.unit.Dp = 16.dp,
    modifier: Modifier = Modifier,
) {
    val ufuq = LocalUfuqColors.current
    var search by rememberSaveable { mutableStateOf("") }
    var filter by rememberSaveable { mutableStateOf(TrayClipFilter.ALL) }
    val clipFilterOptions = remember {
        TrayClipFilter.entries.map {
            DroppyFilterOption(it, it.label, "clip_filter_${it.name.lowercase()}")
        }
    }

    val filtered = remember(items, search, filter) {
        items.filter { clip ->
            val matchesQuery = search.isBlank() || clip.content.contains(search, ignoreCase = true)
            val matchesFilter = when (filter) {
                TrayClipFilter.ALL -> true
                TrayClipFilter.PINNED -> clip.isPinned
                TrayClipFilter.LINK -> clip.kind == "LINK"
                TrayClipFilter.CODE -> clip.kind == "CODE"
            }
            matchesQuery && matchesFilter
        }
    }

    LazyColumn(
        modifier = modifier,
        contentPadding = PaddingValues(start = horizontalPadding, end = horizontalPadding, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item(key = "clip_controls") {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                DroppyCapsuleButton(
                    label = "Capture Clipboard",
                    icon = Icons.Rounded.ContentPaste,
                    primary = true,
                    onClick = onCaptureClipboard,
                    modifier = Modifier
                        .weight(1f)
                        .testTag("capture_clipboard_button"),
                )
                DroppyCapsuleButton(
                    label = null,
                    icon = Icons.Rounded.Add,
                    contentDescription = "Add clip manually",
                    primary = false,
                    onClick = onOpenManualAdd,
                    modifier = Modifier.testTag("add_manual_clip_button"),
                )
            }
        }

        item(key = "clip_search") {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                OutlinedTextField(
                    value = search,
                    onValueChange = { search = it },
                    placeholder = { Text("Search clips…", color = ufuq.mutedText) },
                    leadingIcon = { Icon(Icons.Rounded.Search, contentDescription = null, tint = ufuq.mutedText) },
                    trailingIcon = if (search.isNotEmpty()) {
                        {
                            IconButton(
                                onClick = { search = "" },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.Close,
                                    contentDescription = "Clear search",
                                    tint = ufuq.mutedText,
                                )
                            }
                        }
                    } else {
                        null
                    },
                    singleLine = true,
                    shape = RoundedCornerShape(999.dp),
                    colors = OutlinedTextFieldDefaults.colors(
                        focusedContainerColor = ufuq.glassSurface,
                        unfocusedContainerColor = ufuq.glassSurface,
                        focusedBorderColor = ufuq.selectionBlue.copy(alpha = 0.6f),
                        unfocusedBorderColor = ufuq.glassBorder,
                    ),
                    modifier = Modifier
                        .fillMaxWidth()
                        .testTag("clipboard_search_input"),
                )
                SectionHeader(
                    title = "History (${filtered.size})",
                    trailingLabel = if (items.any { !it.isPinned }) "Clear Unpinned" else null,
                    onTrailingClick = onClearUnpinned,
                )
                DroppyPillFilterRow(
                    options = clipFilterOptions,
                    selected = filter,
                    onSelect = { filter = it },
                )
            }
        }

        if (filtered.isEmpty()) {
            item(key = "clip_empty") {
                EmptyGlassState(
                    icon = Icons.Rounded.ContentPaste,
                    title = "No Clips Yet",
                    description = "Tap Capture Clipboard to snapshot your Android clipboard, or save a snippet manually.",
                    accent = ufuq.antigravityAccent,
                    actionLabel = "Capture Now",
                    onAction = onCaptureClipboard,
                )
            }
        } else {
            items(filtered, key = { it.id }) { clip ->
                DroppySwipeToDelete(onDelete = { onDelete(clip) }) {
                    TrayClipboardCard(
                        clip = clip,
                        onCopy = { onCopyText(clip.content) },
                        onTogglePin = { onTogglePin(clip) },
                        onDelete = { onDelete(clip) },
                        onBeam = { onBeamClip(clip) },
                    )
                }
            }
        }
    }
}

@Composable
private fun TrayClipboardCard(
    clip: ClipboardEntity,
    onCopy: () -> Unit,
    onTogglePin: () -> Unit,
    onDelete: () -> Unit,
    onBeam: () -> Unit,
) {
    val ufuq = LocalUfuqColors.current
    val accent = when (clip.kind) {
        "LINK" -> ufuq.horizonCyan
        "CODE" -> ufuq.claudeAccent
        else -> ufuq.antigravityAccent
    }

    GlassCard(
        accentGlow = if (clip.isPinned) accent else null,
        onClick = onCopy,
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween,
        ) {
            Surface(
                shape = RoundedCornerShape(999.dp),
                color = accent.copy(alpha = 0.16f),
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 9.dp, vertical = 3.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(4.dp),
                ) {
                    Icon(
                        imageVector = when (clip.kind) {
                            "LINK" -> Icons.Rounded.Link
                            "CODE" -> Icons.Rounded.Code
                            else -> Icons.Rounded.ContentCopy
                        },
                        contentDescription = null,
                        tint = accent,
                        modifier = Modifier.size(12.dp),
                    )
                    Text(
                        text = clip.kind,
                        style = MaterialTheme.typography.labelSmall,
                        color = accent,
                    )
                }
            }
            Text(
                text = "${clip.originLabel} · ${formatRelativeTime(clip.createdAtMillis)}",
                style = MaterialTheme.typography.labelSmall,
                color = ufuq.mutedText,
            )
        }
        Spacer(Modifier.height(10.dp))
        Text(
            text = clip.content,
            style = if (clip.kind == "CODE") {
                MaterialTheme.typography.bodySmall.copy(fontFamily = JetBrainsMonoFamily)
            } else {
                MaterialTheme.typography.bodyMedium
            },
            maxLines = 4,
            overflow = TextOverflow.Ellipsis,
        )
        Spacer(Modifier.height(6.dp))
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.End,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconButton(onClick = onBeam, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.FileUpload,
                    contentDescription = "Beam to Mac",
                    tint = ufuq.horizonCyan,
                )
            }
            IconButton(onClick = onCopy, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(Icons.Rounded.ContentCopy, contentDescription = stringResource(R.string.action_copy))
            }
            IconButton(onClick = onTogglePin, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.PushPin,
                    contentDescription = stringResource(R.string.action_pin),
                    tint = if (clip.isPinned) accent else ufuq.mutedText,
                )
            }
            IconButton(onClick = onDelete, modifier = Modifier.minimumInteractiveComponentSize()) {
                Icon(
                    imageVector = Icons.Rounded.DeleteOutline,
                    contentDescription = stringResource(R.string.action_delete),
                    tint = ufuq.critical,
                )
            }
        }
    }
}

@Composable
private fun NotesPane(
    notes: List<QuickNoteEntity>,
    onCreateNote: () -> Unit,
    onEditNote: (QuickNoteEntity) -> Unit,
    onTogglePin: (QuickNoteEntity) -> Unit,
    onDelete: (QuickNoteEntity) -> Unit,
    onCopyText: (String) -> Unit,
    onBeamNote: (QuickNoteEntity) -> Unit = {},
    horizontalPadding: androidx.compose.ui.unit.Dp = 16.dp,
    modifier: Modifier = Modifier,
) {
    val context = LocalContext.current
    val ufuq = LocalUfuqColors.current

    LazyColumn(
        modifier = modifier,
        contentPadding = PaddingValues(start = horizontalPadding, end = horizontalPadding, top = 8.dp, bottom = 24.dp),
        verticalArrangement = Arrangement.spacedBy(14.dp),
    ) {
        item(key = "notes_header") {
            DroppyCapsuleButton(
                label = "New Quick Note",
                icon = Icons.Rounded.EditNote,
                primary = true,
                onClick = onCreateNote,
                modifier = Modifier
                    .fillMaxWidth()
                    .testTag("create_note_button"),
            )
        }

        if (notes.isEmpty()) {
            item(key = "notes_empty") {
                EmptyGlassState(
                    icon = Icons.Rounded.StickyNote2,
                    title = "No Quick Notes",
                    description = "Capture prompts, commands, or scratchpad notes right in your companion.",
                    accent = ufuq.prayerAccent,
                    actionLabel = "Create First Note",
                    onAction = onCreateNote,
                )
            }
        } else {
            items(notes, key = { it.id }) { note ->
                DroppySwipeToDelete(onDelete = { onDelete(note) }) {
                    GlassCard(
                        accentGlow = if (note.isPinned) ufuq.prayerAccent else null,
                        onClick = { onEditNote(note) },
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Text(
                                text = note.title,
                                style = MaterialTheme.typography.titleMedium,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            Text(
                                text = formatRelativeTime(note.updatedAtMillis),
                                style = MaterialTheme.typography.labelSmall,
                                color = ufuq.mutedText,
                            )
                        }
                        if (note.body.isNotBlank()) {
                            Spacer(Modifier.height(6.dp))
                            Text(
                                text = note.body,
                                style = MaterialTheme.typography.bodyMedium,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                maxLines = 5,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                        Spacer(Modifier.height(6.dp))
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.End,
                        ) {
                            IconButton(
                                onClick = { onBeamNote(note) },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.FileUpload,
                                    contentDescription = "Beam to Mac",
                                    tint = ufuq.horizonCyan,
                                )
                            }
                            IconButton(
                                onClick = { onCopyText("${note.title}\n${note.body}".trim()) },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(Icons.Rounded.ContentCopy, contentDescription = stringResource(R.string.action_copy))
                            }
                            IconButton(
                                onClick = {
                                    val intent = Intent(Intent.ACTION_SEND).apply {
                                        type = "text/plain"
                                        putExtra(Intent.EXTRA_SUBJECT, note.title)
                                        putExtra(Intent.EXTRA_TEXT, "${note.title}\n\n${note.body}".trim())
                                    }
                                    context.startActivity(Intent.createChooser(intent, "Share Note"))
                                },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(Icons.Rounded.Share, contentDescription = stringResource(R.string.action_share))
                            }
                            IconButton(
                                onClick = { onTogglePin(note) },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.PushPin,
                                    contentDescription = stringResource(R.string.action_pin),
                                    tint = if (note.isPinned) ufuq.prayerAccent else ufuq.mutedText,
                                )
                            }
                            IconButton(
                                onClick = { onDelete(note) },
                                modifier = Modifier.minimumInteractiveComponentSize(),
                            ) {
                                Icon(
                                    imageVector = Icons.Rounded.DeleteOutline,
                                    contentDescription = stringResource(R.string.action_delete),
                                    tint = ufuq.critical,
                                )
                            }
                        }
                    }
                }
            }
        }
    }
}
